using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace CleanUninstaller;

// One line of the leftovers list.
public sealed class ResidueRow : INotifyPropertyChanged
{
    public required Residue Item { get; init; }
    public string Owner { get; init; } = ""; // the app it belongs to, when several are shown together

    public string Location => Item.Location;
    public int Risk => Item.Risk;
    public string RiskText => Item.RiskText;
    public string RiskColor => Item.RiskColor;
    public string RiskBackground => Item.RiskBackground;

    public bool CanRemove { get; set; }

    private bool _selected;
    public bool IsSelected { get => _selected; set { _selected = value; Changed(); } }

    private string _summary = "";
    public string Summary { get => _summary; set { _summary = value; Changed(); } }

    public string Note { get; set; } = ""; // why it cannot be removed, or what went wrong

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}

// Window shown right after a successful uninstall.
public partial class ResultWindow : Window
{
    private readonly string _program;
    private readonly InstalledProgram? _broken; // set when cleaning up a broken program
    private readonly List<ResidueRow> _rows = new();
    private bool _expert;
    private bool _busy;
    private bool _removedSomething;
    private bool _ticking; // many boxes are being ticked at once

    private ResultWindow(InstalledProgram p, List<Residue> residues, bool expert,
                         IReadOnlyDictionary<string, string>? owners)
    {
        _program = p.Name;
        _broken = p.CanCleanUp ? p : null;
        _expert = expert;

        var guard = new SafetyGuard(_broken?.Id ?? "");
        foreach (var r in residues)
        {
            var refusal = guard.Check(r);
            var owner = owners is not null && owners.TryGetValue(r.Location, out var name) ? name : "";
            var row = new ResidueRow { Item = r, Owner = owner, CanRemove = refusal.Length == 0, Note = refusal };
            // Only what certainly belongs to the program is ticked in advance.
            row.IsSelected = row.CanRemove && r.Risk == 1 && !r.PersonalData && !p.IsProtected;
            row.PropertyChanged += (_, _) => { if (!_ticking) UpdateRemoveButton(); };
            _rows.Add(row);
        }

        InitializeComponent();
        WindowStyler.UseDarkTitleBar(this);
        Closing += (_, e) => e.Cancel = _busy;

        TitleText.Text = _broken is null ? p.Name + " was uninstalled" : "Leftovers of " + p.Name;
        Render();
    }

    public static void Present(Window? owner, InstalledProgram p, List<Residue> residues, bool expert,
                               string? title = null, IReadOnlyDictionary<string, string>? owners = null)
    {
        var window = new ResultWindow(p, residues, expert, owners);
        if (title is not null) window.TitleText.Text = title;
        if (owner is not null) window.Owner = owner;
        window.ShowDialog();
    }

    private static bool IsFileOrFolder(ResidueRow r) => r.Item.Kind is ResidueKind.Folder or ResidueKind.File;

    // The lines on screen. Only these can be removed: nothing hidden is ever touched.
    private List<ResidueRow> Visible()
    {
        // Guided mode shows files and folders. Registry keys, startup entries and services are Expert detail.
        if (!_expert) return _rows.Where(IsFileOrFolder).ToList();
        if (FilterFiles.IsChecked == true) return _rows.Where(IsFileOrFolder).ToList();
        if (FilterRegistry.IsChecked == true) return _rows.Where(r => r.Item.Kind is ResidueKind.RegistryKey or ResidueKind.PathEntry).ToList();
        if (FilterStartup.IsChecked == true)
            return _rows.Where(r => r.Item.Kind is ResidueKind.StartupEntry or ResidueKind.Service
                or ResidueKind.ScheduledTask or ResidueKind.FirewallRule).ToList();
        return _rows.ToList();
    }

    private void Render()
    {
        if (ResiduesGrid is null || RemoveButton is null) return;

        foreach (var row in _rows)
        {
            var reason = _expert ? row.Item.Summary : PlainReason(row.Item);
            if (row.Note.Length > 0) reason = row.Note + " · " + reason;
            row.Summary = row.Owner.Length > 0 ? row.Owner + " · " + reason : reason;
        }

        var visible = Visible();
        var hidden = _rows.Count - _rows.Count(IsFileOrFolder);

        FilterBar.Visibility = _expert && _rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SubtitleText.Text = _rows.Count == 0
            ? (_removedSomething ? "All leftovers were removed." : "No leftovers were found.")
            : Words.Count(_rows.Count, "leftover", "leftovers")
              + ". Tick what you want to remove: it goes to the Safe Vault for " + Quarantine.Days + " days."
              + (_rows.Count(r => !r.CanRemove) is > 0 and var kept
                  ? " " + Words.Count(kept, "is", "are").Replace(" ", " of them ") + " protected: the line says why."
                  : "");

        ResiduesGrid.ItemsSource = visible;
        ResiduesGrid.Visibility = visible.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Visibility = visible.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        EmptyText.Text = _rows.Count == 0 ? (_removedSomething ? "Nothing left to remove" : "Nothing left behind")
            : _expert ? "Nothing in this category" : "No files or folders left behind";

        TechnicalButton.Visibility = !_expert && hidden > 0 ? Visibility.Visible : Visibility.Collapsed;
        TechnicalButton.Content = "Show " + hidden + (hidden == 1 ? " technical item" : " technical items");
        UpdateRemoveButton();
    }

    // Ticks everything on screen that can be removed; pressed again, unticks it.
    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var rows = Visible().Where(r => r.CanRemove).ToList();
        var tick = rows.Any(r => !r.IsSelected);
        _ticking = true;
        foreach (var row in rows) row.IsSelected = tick;
        _ticking = false;
        UpdateRemoveButton();
    }

    private void UpdateRemoveButton()
    {
        if (RemoveButton is null || ResiduesGrid is null || PermanentBox is null) return;

        var chosen = Visible().Where(r => r.CanRemove && r.IsSelected).ToList();
        RemoveButton.IsEnabled = !_busy && chosen.Count > 0;
        RemoveButton.Content = chosen.Count == 0 ? "Remove selected" : "Remove " + chosen.Count + " selected";
        PermanentBox.Visibility = chosen.Any(r => r.Item.PersonalData) ? Visibility.Visible : Visibility.Collapsed;
        var removable = Visible().Where(r => r.CanRemove).ToList();
        SelectAllButton.Visibility = removable.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SelectAllButton.Content = removable.All(r => r.IsSelected) ? "Clear selection" : "Select all";
    }

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        var chosen = Visible().Where(r => r.CanRemove && r.IsSelected).ToList();
        if (chosen.Count == 0 || _busy) return;

        var personal = chosen.Count(r => r.Item.PersonalData);
        var permanent = personal > 0 && PermanentBox.IsChecked == true;
        var doubtful = chosen.Count(r => r.Risk > 1);

        // Once its entry is gone, a broken program can no longer be searched again.
        var leavesBehind = _broken is not null
            && chosen.Any(r => r.Location == _broken.RegistryPath)
            && _rows.Any(r => r.CanRemove && !chosen.Contains(r));

        var message = Words.Count(chosen.Count, "item", "items") + " will be moved to the Safe Vault."
            + (doubtful == 1 ? "\n\n1 of them is marked Check or Careful: make sure it really is a leftover."
                : doubtful > 1 ? "\n\n" + doubtful + " of them are marked Check or Careful: make sure they really are leftovers."
                : "")
            + (personal > 0 ? "\n\n" + personal + " may contain your personal files." : "")
            + (leavesBehind ? "\n\nThe app will leave the list: what you did not tick cannot be searched again." : "");
        if (!ThemedDialog.Ask(this, "Remove leftovers?", message, "Remove", "Cancel",
                doubtful > 0 ? DialogKind.Warning : DialogKind.Question)) return;

        if (permanent && !ThemedDialog.Ask(this, "Delete personal files for good?",
                Words.Count(personal, "item", "items") + " that may contain your files will be deleted with no copy. This cannot be undone.",
                "Delete for good", "Cancel", DialogKind.Warning)) return;

        _busy = true;
        UpdateRemoveButton();
        ResiduesGrid.IsEnabled = false;
        var closeWhenDone = false;
        try
        {
            // Services and tasks first (they may keep files in use), then the deepest items,
            // so a folder and something inside it do not collide.
            // The entry of a broken program goes last, and only if everything else worked.
            var entry = _broken?.RegistryPath;
            var ordered = chosen
                .OrderBy(r => r.Location == entry)
                .ThenBy(r => r.Item.Kind switch { ResidueKind.Service => 0, ResidueKind.ScheduledTask => 1, _ => 2 })
                .ThenByDescending(r => r.Location.Length)
                .ToList();
            var results = await Task.Run(() =>
            {
                if (_broken is not null)
                {
                    // The drive may have been unplugged, or the program reinstalled, meanwhile.
                    var now = ProgramScanner.Scan().FirstOrDefault(x => x.Id == _broken.Id);
                    if (now is not null && !now.CanCleanUp)
                        throw new InvalidOperationException(
                            "The state of this app has changed, so nothing was removed. Close this window and refresh the list.");
                }

                var guard = new SafetyGuard(_broken?.Id ?? "");
                // One Safe Vault entry for each app, so that each can be restored or deleted on its own.
                var sessions = new Dictionary<string, QuarantineSession>(StringComparer.OrdinalIgnoreCase);
                QuarantineSession SessionFor(ResidueRow row)
                {
                    var name = row.Owner.Length > 0 ? row.Owner : _program;
                    if (!sessions.TryGetValue(name, out var found))
                        sessions[name] = found = Quarantine.NewSession(name);
                    return found;
                }
                var done = new List<(ResidueRow Row, string Error)>();
                foreach (var row in ordered)
                {
                    var error = row.Location == entry && done.Any(d => d.Error.Length > 0)
                        ? "Kept in the list so that you can try again"
                        : guard.Check(row.Item); // checked again at the moment of removal
                    if (error.Length == 0)
                        error = Quarantine.Remove(row.Item, SessionFor(row), permanent && row.Item.PersonalData);
                    done.Add((row, error));
                }
                return done;
            });

            foreach (var (row, error) in results)
            {
                if (error.Length == 0)
                {
                    _rows.Remove(row);
                    _removedSomething = true;
                }
                else
                {
                    row.Note = "Not removed: " + error;
                    row.IsSelected = false;
                }
            }

            var failed = results.Count(r => r.Error.Length > 0);
            ThemedDialog.Notify(this, failed == 0 ? "Leftovers removed" : "Some items were not removed",
                (results.Count - failed) + " removed" + (failed > 0 ? ", " + failed + " not removed (see the list)." : ".")
                    + (results.Any(r => r.Error.Length == 0 && r.Row.Item.Kind is ResidueKind.Service
                           or ResidueKind.PathEntry) ? "\n\nRestart Windows to complete the change." : ""),
                failed == 0 ? DialogKind.Success : DialogKind.Warning);

            // Nothing left to decide on: the window closes by itself. Otherwise it stays, because it cannot be reopened.
            closeWhenDone = failed == 0 && _rows.Count == 0;
        }
        catch (Exception ex)
        {
            ThemedDialog.Notify(this, "Removal stopped", ex.Message, DialogKind.Error);
        }
        finally
        {
            _busy = false;
            ResiduesGrid.IsEnabled = true;
            Render();
            if (closeWhenDone) Close();
        }
    }

    private static string PlainReason(Residue r) => r.Risk switch
    {
        1 => "Left behind by this app",
        2 => "Has a similar name: check before removing",
        _ => "May contain your settings or personal files",
    };

    private void Filter_Checked(object sender, RoutedEventArgs e) => Render();

    private void TechnicalButton_Click(object sender, RoutedEventArgs e)
    {
        _expert = true;
        Render();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
