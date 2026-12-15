using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CleanUninstaller;

// One app of Get Apps.
public sealed class GetAppRow : INotifyPropertyChanged
{
    private bool _selected, _shown = true;
    private string _installed = "", _available = "", _result = "";
    private bool _failed;

    public string Name { get; init; } = "";
    public string Id { get; init; } = "";
    public string Publisher { get; init; } = "";
    public string Description { get; init; } = "";
    public string Site { get; init; } = "";   // official page
    public string Host { get; init; } = "";   // where winget downloads it from
    public string Offered { get; init; } = ""; // version found by a search

    public string Initial => Name.Length > 0 ? Name.Substring(0, 1).ToUpperInvariant() : "?";
    public string BadgeColor => Palette.BadgeFor(Name);
    // The logo built into the app; for the others, the icon of the installed app.
    private ImageSource? _bundled, _local;
    private bool _looked;
    public ImageSource? Icon
    {
        get
        {
            if (!_looked)
            {
                _looked = true;
                _bundled = LoadIcon(Id);
            }
            return _bundled ?? _local;
        }
    }
    public ImageSource? LocalIcon { set { if (_local != value) { _local = value; Changed(); } } }
    public Visibility LetterVisibility => Icon is null ? Visibility.Visible : Visibility.Collapsed;

    // The files in the Icons folder are named after the winget id.
    private static ImageSource? LoadIcon(string id)
    {
        var name = Regex.Replace(id.ToLowerInvariant().Replace('.', '-'), "[^a-z0-9-]", "_");
        try
        {
            var image = new BitmapImage(new Uri("pack://application:,,,/Icons/" + name + ".png", UriKind.Absolute));
            image.Freeze();
            return image;
        }
        catch (IOException)
        {
            return null; // no logo for this app
        }
    }

    public bool HasSite => Site.Length > 0;
    public string About => Description.Length > 0 ? Description : "No description: this app is not in CleanWin's catalog.";
    public string SiteLabel => Uri.TryCreate(Site, UriKind.Absolute, out var u)
        ? (u.Host + u.AbsolutePath).TrimEnd('/') : "";

    public bool IsSelected { get => _selected; set { _selected = value; Changed(); } }
    public bool Shown { get => _shown; set { if (_shown != value) { _shown = value; Changed(); } } }
    public string Installed { get => _installed; set { _installed = value; Changed(); } }
    public string Available { get => _available; set { _available = value; Changed(); } }
    public bool IsInstalled => Installed.Length > 0;
    public bool HasUpdate => Available.Length > 0;

    // What happened last, otherwise whether the app is on this PC.
    private string Status => _result.Length > 0 ? _result
        : HasUpdate ? "Update: " + Installed + " → " + Available : IsInstalled ? "Installed" : "";

    public string Subtitle => Status.Length > 0 ? Status : Publisher.Length > 0 ? Publisher : Offered;

    public Brush SubtitleColor => Palette.Brush(Status.Length == 0 ? "#555555"
        : _failed ? Palette.Red : _result.Length == 0 && HasUpdate ? Palette.Orange : Palette.Green);

    public string Details => _result.Length > 0 ? _result
        : HasUpdate ? "Installed " + Installed + " · version " + Available + " is available"
        : IsInstalled ? "Already installed, version " + Installed : "";

    public void Report(string result, bool failed = false)
    {
        _result = result;
        _failed = failed;
        Changed();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}

// A category and its cards.
public sealed class AppGroup : INotifyPropertyChanged
{
    private bool _open = true, _searching;

    public string Name { get; init; } = "";
    public List<GetAppRow> Items { get; init; } = new();
    public bool IsOpen { get => _open; set { _open = value; Refresh(); } }
    public int Count => Items.Count(r => r.Shown);
    public bool HasShown => Count > 0;
    public bool ShowCards => _open || _searching; // a search opens folded categories

    public void Refresh(bool? searching = null)
    {
        _searching = searching ?? _searching;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

// Apps to install and update with winget.
public partial class GetAppsView : UserControl
{
    private const string AllCategories = "All";

    private readonly List<AppGroup> _groups = new(); // the catalog
    // Just long enough not to flash while the mouse crosses the cards.
    private readonly DispatcherTimer _openTip = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private FrameworkElement? _hovered;
    private bool _again; // another reading was asked for while one was running
    private readonly Dictionary<string, GetAppRow> _known = new(StringComparer.OrdinalIgnoreCase); // by id
    private List<GetAppRow> _updates = new();
    private List<GetAppRow>? _results; // of the last search in winget, or a pasted list
    private string _resultsTitle = "";
    private Dictionary<string, WingetPackage> _installed = new(StringComparer.OrdinalIgnoreCase);
    private string _category = AllCategories;
    private bool _busy, _reading, _read, _stop;
    private CancellationTokenSource? _current;

    // Raised after apps were installed or updated, so that the other lists are read again.
    public event Action? Changed;

    // Raised when the installed apps and their updates have been read.
    public event Action? Read;

    // Set by the main window: false while another job is running.
    public Func<bool>? CanStart { get; set; }

    public bool IsRunning => _busy;

    // Set by the main window: the screen that shows the installation.
    private InstallView? _screen;
    public InstallView? Screen
    {
        set
        {
            _screen = value;
            if (value is null) return;
            value.StopAfterAsked += StopAfterThis;
            value.ForceStopAsked += ForceStop;
        }
    }

    private Window? Host => Window.GetWindow(this);

    public GetAppsView()
    {
        InitializeComponent();
        Resources["CardColumns"] = 4;
        foreach (var category in AppCatalog.All().GroupBy(a => a.Category))
        {
            var group = new AppGroup { Name = category.Key, Items = category.Select(Row).ToList() };
            _groups.Add(group);
        }
        CatalogList.ItemsSource = _groups;

        foreach (var category in new[] { AllCategories }.Concat(_groups.Select(g => g.Name)))
        {
            var chip = new RadioButton
            {
                Content = category,
                GroupName = "GetCategory",
                Style = (Style)FindResource("Segment"),
                Margin = new Thickness(0, 0, 4, 4),
                IsChecked = category == AllCategories,
            };
            chip.Click += (_, _) =>
            {
                _category = category;
                _results = null;
                SearchBox.Text = "";
                foreach (var group in _groups.Where(g => g.Name == category)) group.IsOpen = true;
                Show();
                Scroller.ScrollToTop();
            };
            CategoryBar.Children.Add(chip);
        }

        _openTip.Tick += (_, _) =>
        {
            _openTip.Stop();
            if (_hovered is null || !_hovered.IsMouseOver) return;
            ShowTip(_hovered);
        };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) HideTip();
            else UseInstalledIcons(); // icons of installed apps arrive a little after the list
        };
        Show();
    }

    private GetAppRow Row(CatalogApp app) => Keep(new GetAppRow
    {
        Name = app.Name, Id = app.Id, Publisher = app.Publisher,
        Description = app.Description, Site = app.Site, Host = app.Host,
    });

    // An app that is not in the catalog.
    private GetAppRow Row(string name, string id, string offered) =>
        _known.TryGetValue(id, out var existing) ? existing
            : Keep(new GetAppRow { Name = name, Id = id, Offered = offered });

    private GetAppRow Keep(GetAppRow row)
    {
        row.PropertyChanged += (_, _) => UpdateButtons();
        _known[row.Id] = row;
        return row;
    }

    // ---------- The card over an app ----------

    private void ShowTip(FrameworkElement card)
    {
        if (card.DataContext is not GetAppRow row) return;
        Tip.IsOpen = false;
        TipCard.DataContext = row;
        TipSiteRow.Visibility = row.Site.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        TipHostRow.Visibility = row.Host.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Tip.PlacementTarget = card;
        Tip.IsOpen = true;
    }

    private void HideTip()
    {
        _openTip.Stop();
        Tip.IsOpen = false;
    }

    private void Card_Enter(object sender, MouseEventArgs e)
    {
        HideTip();
        _hovered = (FrameworkElement)sender;
        _openTip.Start();
    }

    private void Card_Leave(object sender, MouseEventArgs e) => HideTip();

    // Explorer opens the browser with normal rights, not as administrator.
    private void Site_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not GetAppRow row
            || !Uri.TryCreate(row.Site, UriKind.Absolute, out var site)
            || (site.Scheme != Uri.UriSchemeHttps && site.Scheme != Uri.UriSchemeHttp)) return;
        HideTip();
        try
        {
            Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                "\"" + site.AbsoluteUri + "\"");
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void Scroller_Scrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.VerticalChange != 0) HideTip();
    }

    private void Scroller_SizeChanged(object sender, SizeChangedEventArgs e) =>
        Resources["CardColumns"] = Math.Max(1, (int)(e.NewSize.Width / 215));

    private void Group_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is AppGroup group) group.IsOpen = !group.IsOpen;
    }

    // Called each time the page is opened. winget is slow: it is read once, then on request.
    public async void Opened()
    {
        if (!_read && !_busy) await ReadAsync();
    }

    public void Stop()
    {
        _stop = true;
        _current?.Cancel();
    }

    private async Task ReadAsync()
    {
        if (_reading) { _again = true; return; }
        _reading = true;
        UpdateButtons();
        StatusText.Text = "Reading your apps and looking for updates...";
        Show();
        try
        {
            var installed = await Task.Run(() => WingetEngine.InstalledAsync());
            var updates = await Task.Run(() => WingetEngine.UpdatesAsync());

            _installed = new Dictionary<string, WingetPackage>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in installed) _installed[p.Id] = p;

            // Lines already there are kept, with their tick and what happened to them.
            var before = _updates.ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);
            _updates = updates.DistinctBy(p => p.Id, StringComparer.OrdinalIgnoreCase).Select(p =>
            {
                if (!before.TryGetValue(p.Id, out var row))
                {
                    _known.TryGetValue(p.Id, out var known);
                    row = new GetAppRow
                    {
                        Name = p.Name, Id = p.Id, Publisher = known?.Publisher ?? "",
                        Description = known?.Description ?? "", Site = known?.Site ?? "", Host = known?.Host ?? "",
                    };
                    row.PropertyChanged += (_, _) => UpdateButtons();
                }
                row.Installed = p.Version;
                row.Available = p.Available;
                return row;
            }).ToList();

            foreach (var row in _known.Values) Mark(row);
            _read = true;
            StatusText.Text = Words.Count(_updates.Count, "update", "updates") + " available";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
        _reading = false;
        UpdatesTab.Content = _read ? "Updates (" + _updates.Count + ")" : "Updates";
        Show();
        if (_read) Read?.Invoke();
        if (_again)
        {
            _again = false;
            await ReadAsync();
        }
    }

    // ---------- For Installed Apps ----------

    // Reads again what is installed and what can be updated.
    public Task CheckAsync() => ReadAsync();

    // winget prints the name that Windows shows for the app, so apps are matched by it.
    // Id is "" when winget does not know the app; Available is "" when there is nothing newer.
    public (string Id, string Available) Lookup(string name, string version, bool onlyOneWithThisName)
    {
        var matches = _installed.Values
            .Where(p => p.Name.Trim().Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        var match = matches.FirstOrDefault(p => p.Version == version)
                    ?? (onlyOneWithThisName && matches.Count == 1 ? matches[0] : null);
        if (match is null) return ("", "");
        var update = _updates.FirstOrDefault(u => u.Id.Equals(match.Id, StringComparison.OrdinalIgnoreCase));
        return (match.Id, update?.Available ?? "");
    }

    public async Task UpdateAsync(string id)
    {
        var row = _updates.FirstOrDefault(u => u.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (row is null || _busy) return;
        UpdatesTab.IsChecked = true;
        SearchBox.Text = "";
        await RunAsync(new List<GetAppRow> { row });
    }

    private void Mark(GetAppRow row)
    {
        // Chrome installed by the other package (see RunAsync) is still Chrome.
        row.Installed = _installed.TryGetValue(row.Id, out var p)
                        || (row.Id == "Google.Chrome" && _installed.TryGetValue("Google.Chrome.EXE", out p))
            ? p.Version : "";
        row.Available = _updates.FirstOrDefault(u => u.Id.Equals(row.Id, StringComparison.OrdinalIgnoreCase))?.Available ?? "";
    }

    // ---------- What is on screen ----------

    private void Show()
    {
        if (CatalogList is null) return;
        HideTip();
        var updates = UpdatesTab.IsChecked == true;
        CategoryBar.Visibility = updates ? Visibility.Collapsed : Visibility.Visible;
        SearchButton.Visibility = updates ? Visibility.Collapsed : Visibility.Visible;

        var text = SearchBox.Text.Trim();
        bool Matches(GetAppRow r) => text.Length == 0
            || r.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
            || r.Id.Contains(text, StringComparison.OrdinalIgnoreCase);

        var catalog = !updates && _results is null;
        CatalogList.Visibility = catalog ? Visibility.Visible : Visibility.Collapsed;
        OtherList.Visibility = catalog ? Visibility.Collapsed : Visibility.Visible;

        int shown;
        if (catalog)
        {
            foreach (var group in _groups)
            {
                var wanted = text.Length > 0 || _category == AllCategories || group.Name == _category;
                foreach (var row in group.Items) row.Shown = wanted && Matches(row);
                group.Refresh(searching: text.Length > 0);
            }
            shown = _groups.Sum(g => g.Count);
            OtherList.ItemsSource = null;
        }
        else
        {
            var rows = updates ? _updates : _results!;
            foreach (var row in rows) row.Shown = !updates || Matches(row);
            var group = new AppGroup { Name = updates ? "Updates" : _resultsTitle, Items = rows };
            OtherList.ItemsSource = new[] { group };
            shown = group.Count;
        }

        EmptyText.Text = updates
            ? _reading ? "Looking for updates..." : !_read ? "Updates could not be read"
                : text.Length > 0 ? "No update matches your search" : "Everything is up to date"
            : "Not in the catalog. Press Enter to search all of winget.";
        EmptyText.Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;
        UseInstalledIcons();
        UpdateButtons();
    }

    // Set by the main window: the icon of an installed app, by the name Windows shows.
    public Func<string, ImageSource?>? FindIcon { get; set; }

    private void UseInstalledIcons()
    {
        if (FindIcon is null) return;
        foreach (var row in _known.Values.Concat(_updates).Where(r => r.Icon is null))
            row.LocalIcon = FindIcon(_installed.TryGetValue(row.Id, out var p) ? p.Name : row.Name);
    }

    private List<GetAppRow> Ticked() => UpdatesTab.IsChecked == true
        ? _updates.Where(r => r.IsSelected).ToList()
        : _known.Values.Where(r => r.IsSelected).OrderBy(r => r.Name).ToList();

    // Of the ticked apps, those something can be done for.
    private List<GetAppRow> Actionable() => Ticked().Where(r => !r.IsInstalled || r.HasUpdate).ToList();

    private void UpdateButtons()
    {
        if (InstallButton is null) return;
        var ticked = Ticked().Count;
        var count = Actionable().Count;
        var free = !_busy && !_reading;
        var verb = UpdatesTab.IsChecked == true ? "Update" : "Install";
        InstallButton.Content = count == 0 ? verb + " selected" : verb + " " + count + " selected";
        InstallButton.IsEnabled = free && count > 0;
        UpdateAllButton.IsEnabled = free && _updates.Count > 0;
        StopButton.Visibility = _busy ? Visibility.Visible : Visibility.Collapsed;
        RefreshButton.IsEnabled = free;
        PasteButton.IsEnabled = !_busy;
        ClearButton.IsEnabled = !_busy && ticked > 0;
        SearchButton.IsEnabled = !_busy && SearchBox.Text.Trim().Length >= 2;
    }

    private void Tab_Checked(object sender, RoutedEventArgs e) => Show();

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        _results = null;
        Show();
    }

    private void Search_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && SearchButton.IsEnabled && UpdatesTab.IsChecked != true)
            Search_Click(sender, e);
    }

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        var text = SearchBox.Text.Trim();
        if (text.Length < 2 || _busy) return;
        StatusText.Text = "Searching winget...";
        try
        {
            var found = await Task.Run(() => WingetEngine.SearchAsync(text));
            if (SearchBox.Text.Trim() != text) return; // the person has typed something else
            _results = found.Select(p =>
            {
                var row = Row(p.Name, p.Id, p.Version);
                row.Shown = true;
                Mark(row);
                return row;
            }).ToList();
            _resultsTitle = "From winget";
            StatusText.Text = Words.Count(_results.Count, "result", "results") + " from winget";
            Show();
            if (_results.Count == 0) EmptyText.Text = "winget has no app with this name";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _known.Values) row.Report("");
        await ReadAsync();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in Ticked()) row.IsSelected = false;
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        var ids = Ticked().Select(r => r.Id).ToList();
        if (ids.Count == 0) ids = _installed.Keys.OrderBy(i => i).ToList();
        if (ids.Count == 0)
        {
            ThemedDialog.Notify(Host, "Nothing to copy", "Tick some apps first.", DialogKind.Info);
            return;
        }
        try
        {
            Clipboard.SetText(string.Join(Environment.NewLine, ids));
            StatusText.Text = Words.Count(ids.Count, "app", "apps") + " copied: paste the list into a text file to keep it";
        }
        catch
        {
            StatusText.Text = "The clipboard is in use. Try again.";
        }
    }

    private void Paste_Click(object sender, RoutedEventArgs e)
    {
        string text;
        try { text = Clipboard.GetText(); }
        catch { text = ""; }

        var ids = text.Split(new[] { '\r', '\n', ' ', ',', ';', '\t' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(WingetEngine.IsId).Distinct(StringComparer.OrdinalIgnoreCase).Take(300).ToList();
        if (ids.Count == 0)
        {
            ThemedDialog.Notify(Host, "No list found", "Copy a list of winget ids first, one per line.", DialogKind.Info);
            return;
        }

        CatalogTab.IsChecked = true;
        var rows = ids.Select(id =>
        {
            var row = Row(id, id, "");
            Mark(row);
            row.IsSelected = true;
            return row;
        }).ToList();
        SearchBox.Text = "";
        _results = rows;
        _resultsTitle = "Your list";
        Show();
        StatusText.Text = Words.Count(rows.Count, "app", "apps") + " from your list";
    }

    // ---------- Install and update ----------

    private async void Install_Click(object sender, RoutedEventArgs e) => await RunAsync(Actionable());

    private async void UpdateAll_Click(object sender, RoutedEventArgs e) => await RunAsync(_updates.ToList());

    private async Task RunAsync(List<GetAppRow> chosen)
    {
        if (chosen.Count == 0 || _busy) return;
        if (CanStart is not null && !CanStart())
        {
            ThemedDialog.Notify(Host, "Another job is running",
                "Wait until the uninstall or the check in progress is finished.", DialogKind.Warning);
            return;
        }

        var updates = chosen.Count(r => r.HasUpdate);
        var verb = updates == chosen.Count ? "Update" : "Install";
        var message = string.Join(", ", chosen.Take(12).Select(r => r.Name))
            + (chosen.Count > 12 ? " and " + (chosen.Count - 12) + " more" : "") + "."
            + "\n\nThey are downloaded from their publishers and installed one at a time, without questions. "
            + "Continuing accepts their license agreements. An app that is open may be closed by its installer.";
        if (!ThemedDialog.Ask(Host, verb + " " + Words.Count(chosen.Count, "app", "apps") + "?", message,
                verb, "Cancel", DialogKind.Question)) return;

        HideTip();
        _busy = true;
        _stop = false;
        WingetEngine.Busy = true;
        StopButton.Content = "Stop";
        foreach (var row in chosen) row.Report("Waiting");
        UpdateButtons();
        _screen?.Begin(chosen.Select(r => (r, r.HasUpdate)));

        var done = 0;
        var restart = false;
        var failed = new List<string>();
        var refused = new List<GetAppRow>(); // installers that do not accept an administrator
        var direct = WingetEngine.DownloadDirectly();
        try
        {
            for (var i = 0; i < chosen.Count; i++)
            {
                var row = chosen[i];
                if (_stop)
                {
                    row.Report("Skipped");
                    _screen?.Done(row, "Skipped", failed: true);
                    continue;
                }

                var update = row.HasUpdate;
                var title = (update ? "Updating " : "Installing ") + row.Name + " (" + (i + 1) + " of " + chosen.Count + ")";
                StatusText.Text = title + "...";
                row.Report(update ? "Updating..." : "Installing...");
                _screen?.Start(row);

                _current = new CancellationTokenSource();
                var token = _current.Token;
                var progress = new Progress<string>(line =>
                {
                    if (token.IsCancellationRequested || !_busy) return;
                    StatusText.Text = title + ": " + line;
                    _screen?.Line(line);
                });
                var code = await Task.Run(() => WingetEngine.InstallAsync(row.Id, update,
                    line => ((IProgress<string>)progress).Report(line), token));

                // Google replaces the file behind Chrome's address at every release, often before
                // winget knows. The other Chrome package has one address for each version.
                var chrome = code == WingetEngine.HashMismatch && !token.IsCancellationRequested
                             && row.Id.Equals("Google.Chrome", StringComparison.OrdinalIgnoreCase);
                if (chrome && !update)
                {
                    _screen?.Note("Google's file is newer than winget's list: trying the other Chrome installer");
                    code = await Task.Run(() => WingetEngine.InstallAsync("Google.Chrome.EXE", false,
                        line => ((IProgress<string>)progress).Report(line), token));
                }
                var why = chrome && update
                    ? "Chrome updates itself: open it, then Help > About Google Chrome"
                    : WingetEngine.Explain(code);

                if (token.IsCancellationRequested)
                {
                    row.Report("Stopped", failed: true);
                    _screen?.Done(row, "Stopped", failed: true);
                    failed.Add(row.Name + ": stopped");
                }
                else if (WingetEngine.Succeeded(code))
                {
                    done++;
                    restart |= code != 0;
                    row.Report(WingetEngine.Explain(code));
                    _screen?.Done(row, WingetEngine.Explain(code), failed: false);
                }
                else
                {
                    if (code == WingetEngine.ProhibitsElevation) refused.Add(row);
                    else failed.Add(row.Name + ": " + why);
                    row.Report(why, failed: true);
                    _screen?.Done(row, why, failed: true);
                }
                row.IsSelected = false;
            }
        }
        catch (Exception ex)
        {
            failed.Add(ex.Message);
        }

        direct.Dispose();
        _current = null;
        _busy = false;
        WingetEngine.Busy = false;
        UpdateButtons();

        var summary = Words.Count(done, "app", "apps") + " done"
            + (failed.Count == 0 ? "." : ", " + failed.Count + " with problems:\n\n" + string.Join("\n", failed.Take(8)))
            + (restart ? "\n\nRestart the PC to finish." : "");
        // Refused installers are not in "failed": they are offered another way below.
        var heading = failed.Count == 0 && refused.Count == 0 ? "All done" : "Not everything was done";
        if (_screen is not null)
            _screen.Finish(heading, summary);
        else
            ThemedDialog.Notify(Host, heading, summary,
                failed.Count == 0 ? DialogKind.Success : DialogKind.Warning);

        if (refused.Count > 0 && ThemedDialog.Ask(Host, "Install without administrator rights?",
                string.Join(", ", refused.Select(r => r.Name))
                + "\n\nThese installers refuse to run as administrator. CleanWin can run winget for them "
                + "in a normal window: follow it there, then press the refresh button.",
                "Open window", "Cancel", DialogKind.Question))
        {
            try { WingetEngine.RunWithoutAdmin(refused.Select(r => (r.Id, r.HasUpdate))); }
            catch (Exception ex) { ThemedDialog.Notify(Host, "The window did not open", ex.Message, DialogKind.Error); }
        }

        // The results stay on their lines; only what is installed is read again.
        await ReadAsync();
        Changed?.Invoke();
    }

    // First press: stop after the app being installed. Second press: end it now.
    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (!_stop) StopAfterThis();
        else ForceStop();
    }

    private void StopAfterThis()
    {
        if (!_busy) return;
        _stop = true;
        StopButton.Content = "Force stop";
        StatusText.Text = "Stopping after this app...";
        _screen?.Stopping();
    }

    private void ForceStop()
    {
        var running = _current; // the question may be answered after this app has ended
        if (!_busy || !ThemedDialog.Ask(Host, "Stop the installer now?",
                "An installer stopped halfway can leave the app broken. Do this only if it is stuck.",
                "Stop now", "Keep waiting", DialogKind.Warning)) return;
        if (running != _current) return;
        StopAfterThis();
        running?.Cancel();
    }
}
