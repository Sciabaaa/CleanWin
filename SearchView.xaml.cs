using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CleanUninstaller;

// One line of the results.
public sealed class SearchRow
{
    public string Name { get; init; } = "";
    public string Target { get; init; } = "";    // the item itself; for an app, its folder
    public string Location { get; init; } = "";  // shown next to the name
    public string Glyph { get; init; } = "";
    public ImageSource? Icon { get; init; }
    public bool IsFolder { get; init; }
}

// "Search files": looks in a list of all names kept in memory (FileIndex), so results appear as you type.
// Nothing here changes or opens a file: results are only shown in Explorer.
public partial class SearchView : UserControl
{
    private FileIndex? _index;     // the one that is searched
    private FileIndex? _building;  // being filled; the same as _index the first time, so it can be searched meanwhile
    private CancellationTokenSource? _searchCts;
    private readonly DispatcherTimer _progress = new() { Interval = TimeSpan.FromMilliseconds(500) };

    // The installed apps, so that an app typed here shows up with its folder.
    public Func<IReadOnlyList<InstalledProgram>>? AppsProvider { get; set; }

    public SearchView()
    {
        InitializeComponent();
        _progress.Tick += (_, _) => UpdateStatus();
        ShowRows(new List<SearchRow>(), "");
        UpdateStatus();
    }

    private static SearchProfile CurrentProfile => SearchProfile.For(AppSettings.Current.SearchPreset);

    // ---------- Index ----------

    // Called once when the app has started: Medium and Heavy index without waiting to be opened.
    public async void StartInBackground()
    {
        var delay = CurrentProfile.StartDelaySeconds;
        if (delay < 0) return;
        if (delay > 0) await Task.Delay(delay * 1000);
        if (CurrentProfile.StartDelaySeconds >= 0 && _index is null && _building is null) StartBuild();
    }

    // Called when the page is opened.
    public void Opened()
    {
        var profile = CurrentProfile;
        var stale = false;
        if (_index is not null && _index.Finished is { } finished && profile.RefreshMinutes > 0)
            stale = DateTime.Now - finished > TimeSpan.FromMinutes(profile.RefreshMinutes);

        if (_building is null && (_index is null || stale)) StartBuild();
        UpdateStatus();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            SearchBox.Focus();
            Keyboard.Focus(SearchBox);
        }), DispatcherPriority.Input);
    }

    // Settings: another preset was chosen. What was read for the old one is dropped.
    public void PresetChanged()
    {
        _building?.Cancel();
        _index?.Cancel();
        _building = null;
        _index = null;
        _searchCts?.Cancel();
        _progress.Stop();
        ShowRows(new List<SearchRow>(), "");

        if (IsVisible || CurrentProfile.StartDelaySeconds == 0) StartBuild();
        else StartInBackground();
        UpdateStatus();
    }

    private void StartBuild()
    {
        if (_building is not null) return;

        var index = new FileIndex(CurrentProfile);
        _building = index;
        if (_index is null) _index = index; // the first time it can be searched while it fills
        index.Completed += () => Dispatcher.InvokeAsync(() =>
        {
            if (!ReferenceEquals(_building, index)) return; // replaced meanwhile
            _index = index;
            _building = null;
            _progress.Stop();
            UpdateStatus();
            if (SearchBox.Text.Trim().Length >= 2) _ = RunSearchAsync();
        });
        index.Start();
        _progress.Start();
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        if (_building is not null)
        {
            StatusText.Text = "Indexing... " + _building.Count.ToString("N0", CultureInfo.InvariantCulture) + " items";
        }
        else if (_index is not null && _index.Finished is { } finished)
        {
            StatusText.Text = _index.Count.ToString("N0", CultureInfo.InvariantCulture)
                              + " items, updated " + finished.ToString("HH:mm", CultureInfo.InvariantCulture);
        }
        else
        {
            StatusText.Text = "";
        }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_building is null) StartBuild();
    }

    // ---------- Search ----------

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => _ = RunSearchAsync();

    private async Task RunSearchAsync()
    {
        _searchCts?.Cancel();
        var cts = new CancellationTokenSource();
        _searchCts = cts;

        var text = SearchBox.Text.Trim();
        if (text.Length < 2)
        {
            ShowRows(new List<SearchRow>(), text.Length == 0 ? "" : "Keep typing...");
            return;
        }

        try
        {
            await Task.Delay(70, cts.Token); // a short pause while still typing
        }
        catch (OperationCanceledException)
        {
            return;
        }

        var index = _index;
        if (index is null)
        {
            ShowRows(new List<SearchRow>(), "The index is not ready yet");
            return;
        }
        var apps = AppsProvider?.Invoke();
        var profile = CurrentProfile;

        List<SearchRow> rows;
        try
        {
            rows = await Task.Run(() => BuildRows(text, index, apps, profile, cts.Token), cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (cts.IsCancellationRequested) return;

        ShowRows(rows, rows.Count > 0 ? "" : index.IsDone ? "Nothing found" : "Nothing found yet: still indexing...");
    }

    private static List<SearchRow> BuildRows(string text, FileIndex index, IReadOnlyList<InstalledProgram>? apps,
                                             SearchProfile profile, CancellationToken ct)
    {
        var tokens = FileIndex.Tokens(text);
        var rows = new List<SearchRow>();

        // Apps first, each with its folder.
        if (apps is not null)
        {
            var matches = apps
                .Select(p => (App: p, Score: FileIndex.Score(p.Name, tokens, false, 0)))
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.App.Name.Length)
                .Take(4)
                .ToList();
            foreach (var (app, _) in matches)
            {
                ct.ThrowIfCancellationRequested();
                var folder = "";
                try { folder = ProgramFolders.Resolve(app, apps).Root; }
                catch { /* the folder is not known */ }

                rows.Add(new SearchRow
                {
                    Name = app.Name,
                    Target = folder,
                    Location = folder.Length > 0 ? folder : app.IsStoreApp ? "Store app" : "Folder not known",
                    Glyph = "",
                    Icon = app.Icon,
                    IsFolder = true,
                });
            }
        }

        var hits = index.Search(tokens, profile.MaxResults, ct);
        if (hits is null) throw new OperationCanceledException(ct);

        foreach (var (chunk, i, _) in hits)
        {
            var path = FileIndex.PathOf(chunk, i);
            var name = chunk.Names[i];
            var folder = chunk.Kinds[i] == 1;
            rows.Add(new SearchRow
            {
                Name = name,
                Target = path,
                Location = Path.GetDirectoryName(path) ?? path,
                Glyph = folder ? ""
                    : name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                      || name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? "" : "",
                IsFolder = folder,
            });
        }
        return rows;
    }

    private void ShowRows(List<SearchRow> rows, string message)
    {
        ResultsGrid.ItemsSource = rows;
        ResultsGrid.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = message.Length > 0 ? message
            : SearchBox.Text.Trim().Length == 0 ? "Type to find files, folders and apps" : "";
        EmptyText.Visibility = rows.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---------- Opening ----------

    // A folder opens; a file is shown selected in its folder. Files are never started from here:
    // this app runs as administrator, so anything it started would too.
    private void Reveal(SearchRow? row)
    {
        if (row is null || row.Target.Length == 0) return;
        try
        {
            if (!Directory.Exists(row.Target) && !File.Exists(row.Target))
            {
                StatusText.Text = "That item no longer exists. Update the index.";
                return;
            }
            if (row.IsFolder)
                Process.Start(new ProcessStartInfo { FileName = row.Target.TrimEnd('\\') + @"\", UseShellExecute = true });
            else
                ShowSelected(row.Target);
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not open it: " + ex.Message;
        }
    }

    private static void ShowSelected(string path) =>
        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = "/select,\"" + path + "\"",
            UseShellExecute = true,
        });

    private SearchRow? Chosen => ResultsGrid.SelectedItem as SearchRow;

    private void Row_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is DataGridRow { Item: SearchRow row }) Reveal(row);
    }

    private void ShowInFolder_Click(object sender, RoutedEventArgs e)
    {
        if (Chosen is not { } row || row.Target.Length == 0) return;
        try
        {
            if (Directory.Exists(row.Target) || File.Exists(row.Target)) ShowSelected(row.Target);
            else StatusText.Text = "That item no longer exists. Update the index.";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not open it: " + ex.Message;
        }
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (Chosen is not { } row || row.Target.Length == 0) return;
        try
        {
            Clipboard.SetText(row.Target);
            StatusText.Text = "Path copied";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not copy: " + ex.Message;
        }
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Reveal(Chosen ?? ResultsGrid.Items.OfType<SearchRow>().FirstOrDefault());
            e.Handled = true;
        }
        else if (e.Key == Key.Down && ResultsGrid.Items.Count > 0)
        {
            if (ResultsGrid.SelectedIndex < 0) ResultsGrid.SelectedIndex = 0;
            ResultsGrid.Focus();
            e.Handled = true;
        }
    }

    private void Grid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        Reveal(Chosen);
        e.Handled = true;
    }

    // A right click selects the line under the pointer first, so the menu acts on it.
    private void Grid_RightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var node = e.OriginalSource as DependencyObject;
        while (node is not null && node is not DataGridRow)
            node = node is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        if (node is DataGridRow row) row.IsSelected = true;
    }
}
