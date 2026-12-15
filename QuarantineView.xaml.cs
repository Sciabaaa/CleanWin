using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CleanUninstaller;

// The Safe Vault: first every removal, then the items of one of them.
public partial class QuarantineView : UserControl
{
    // Raised after something was restored, so that the app list is read again.
    public event Action? Restored;

    private Window? Host => Window.GetWindow(this);

    private List<VaultEntry> _entries = new();
    private VaultEntry? _open;                  // the removal whose items are shown
    private List<VaultItemRow> _items = new();
    private bool _ticking;                      // many boxes are being ticked at once
    private Dictionary<string, ImageSource?>? _icons;

    public QuarantineView()
    {
        InitializeComponent();
        UpdateButtons();
    }

    // Called each time the page is opened.
    public void Opened()
    {
        _open = null;
        _items = new();
        Reload();
    }

    private void Reload()
    {
        var sessions = Quarantine.Load();
        _entries = sessions.Select(s => new VaultEntry { Session = s, Icon = IconFor(s.Program) }).ToList();
        foreach (var entry in _entries) entry.PropertyChanged += (_, _) => { if (!_ticking) UpdateButtons(); };
        EntryList.ItemsSource = _entries;

        var none = _entries.Count == 0;
        Tiles.Visibility = ListScroller.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        EmptyPanel.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = "What you remove after an uninstall is kept here for " + Quarantine.Days
                         + " days, so that you can bring it back.";
        InfoText.Text = "Removed items are kept for " + Quarantine.Days
                        + " days. Open a removal to restore or delete single items.";

        var size = ProgramScanner.FormatSize(Quarantine.SizeKb());
        RemovalsText.Text = _entries.Count.ToString();
        ItemsText.Text = sessions.Sum(s => s.Count).ToString("N0");
        SpaceText.Text = size.Length > 0 ? size : "< 1 MB";
        ExpireText.Text = none ? "—" : VaultText.DaysLeft(sessions.Min(s => s.Created)).Replace(" left", "")
            .Replace("Expires today", "Today");

        // The removal that was open may have lost items, or be gone.
        var still = _open is null ? null : _entries.FirstOrDefault(e => e.Session.Id == _open.Session.Id);
        if (still is null)
        {
            _open = null;
            _items = new();
            DetailPanel.Visibility = Visibility.Collapsed;
            ListPanel.Visibility = Visibility.Visible;
        }
        else Open(still);
        UpdateButtons();
    }

    // The logo of the catalog, for the apps that are in it; otherwise a letter.
    private ImageSource? IconFor(string name)
    {
        if (_icons is null)
        {
            _icons = new Dictionary<string, ImageSource?>(StringComparer.OrdinalIgnoreCase);
            var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var app in AppCatalog.All()) ids.TryAdd(app.Name, app.Id);
            _ids = ids;
        }
        if (_icons.TryGetValue(name, out var known)) return known;

        // "Blender 5.0" or "7-Zip (x64)" are found by the name alone.
        var plain = name;
        var at = plain.IndexOf(" (", StringComparison.Ordinal);
        if (at > 0) plain = plain.Substring(0, at);
        var words = plain.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 1 && words[^1].All(c => char.IsDigit(c) || c is '.' or 'v')) words.RemoveAt(words.Count - 1);
        plain = string.Join(" ", words);

        var icon = _ids.TryGetValue(plain, out var id) ? new GetAppRow { Id = id }.Icon : null;
        return _icons[name] = icon;
    }

    private Dictionary<string, string> _ids = new();

    // ---------- Whole removals ----------

    // Newest first: restoring goes back in the opposite order of the removals.
    private List<QuarantineSession> Chosen() =>
        _entries.Where(e => e.IsSelected).Select(e => e.Session).OrderByDescending(s => s.Created).ToList();

    private void UpdateButtons()
    {
        var count = _entries.Count(e => e.IsSelected);
        RestoreButton.IsEnabled = count > 0;
        DeleteButton.IsEnabled = count > 0;
        RestoreButton.Content = count > 1 ? "Restore " + count : "Restore";
        DeleteButton.Content = count > 1 ? "Delete " + count + " permanently" : "Delete permanently";
        SelectAllButton.IsEnabled = _entries.Count > 0;
        SelectAllButton.Content = _entries.Count > 0 && count == _entries.Count ? "Clear selection" : "Select all";

        var ticked = _items.Count(i => i.IsSelected);
        RestoreItemsButton.IsEnabled = ticked > 0;
        DeleteItemsButton.IsEnabled = ticked > 0;
        RestoreItemsButton.Content = ticked > 0 ? "Restore " + ticked : "Restore";
        DeleteItemsButton.Content = ticked > 0 ? "Delete " + ticked + " permanently" : "Delete permanently";
        var shown = Visible();
        TickButton.Content = shown.Count > 0 && shown.All(i => i.IsSelected) ? "Clear selection" : "Select all";
        var hidden = ticked - shown.Count(i => i.IsSelected);
        HintText.Text = ticked == 0 ? "Tick the items to bring back or to delete."
            : hidden > 0 ? hidden + " of the ticked items are in another filter." : "";
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        var tick = _entries.Any(x => !x.IsSelected);
        _ticking = true;
        foreach (var entry in _entries) entry.IsSelected = tick;
        _ticking = false;
        UpdateButtons();
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        var chosen = Chosen();
        if (chosen.Count == 0) return;
        Restore(chosen.Select(s => (s, (IReadOnlyCollection<QuarantineItem>)s.Items.ToList())).ToList());
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var chosen = Chosen();
        if (chosen.Count == 0) return;

        var question = chosen.Count == 1
            ? "These items cannot be recovered afterwards."
            : chosen.Count + " removals (" + Words.Count(chosen.Sum(s => s.Count), "item", "items")
              + ") will be deleted. They cannot be recovered afterwards.";
        if (!ThemedDialog.Ask(Host, "Delete permanently?", question, "Delete", "Cancel", DialogKind.Warning)) return;

        var errors = new List<string>();
        foreach (var session in chosen)
        {
            try
            {
                Quarantine.Delete(session);
            }
            catch (Exception ex)
            {
                errors.Add(session.Program + ": " + ex.Message);
            }
        }
        Reload();
        ShowDeleteErrors(errors);
    }

    // ---------- One removal ----------

    private void Entry_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not VaultEntry entry) return;
        _items = new();
        _open = null;
        FilterAll.IsChecked = true;
        Open(entry);
        UpdateButtons();
    }

    private void Open(VaultEntry entry)
    {
        // What was ticked stays ticked, as far as it is still there.
        var ticked = _open is null ? new HashSet<string>()
            : _items.Where(i => i.IsSelected).Select(i => i.Where + "|" + i.Item.Stored).ToHashSet();
        _open = entry;
        _items = entry.Session.Items.Select(i => new VaultItemRow { Item = i }).ToList();
        foreach (var row in _items)
        {
            row.IsSelected = ticked.Contains(row.Where + "|" + row.Item.Stored);
            row.PropertyChanged += (_, a) =>
            {
                if (!_ticking && a.PropertyName == nameof(VaultItemRow.IsSelected)) UpdateButtons();
            };
        }

        DetailName.Text = entry.Name;
        DetailLetter.Text = entry.Initial;
        DetailBadge.Background = Palette.Brush(entry.BadgeColor);
        DetailBadge.Visibility = entry.LetterVisibility;
        DetailIcon.Source = entry.Icon;
        DetailInfo.Text = entry.WhenText + "  ·  " + entry.LeftText + "  ·  " + entry.Contents;

        FilterFiles.Visibility = Has(VaultText.Files);
        FilterRegistry.Visibility = Has(VaultText.Registry);
        FilterSystem.Visibility = Has(VaultText.System);
        // A filter with nothing left in it goes back to "All".
        if ((FilterFiles.IsChecked == true && !_items.Any(i => i.Group == VaultText.Files))
            || (FilterRegistry.IsChecked == true && !_items.Any(i => i.Group == VaultText.Registry))
            || (FilterSystem.IsChecked == true && !_items.Any(i => i.Group == VaultText.System)))
            FilterAll.IsChecked = true;
        ItemsGrid.ItemsSource = Visible();

        ListPanel.Visibility = Visibility.Collapsed;
        DetailPanel.Visibility = Visibility.Visible;
        _ = MeasureAsync(_items);
    }

    private Visibility Has(string group) =>
        _items.Any(i => i.Group == group) ? Visibility.Visible : Visibility.Collapsed;

    // Folders can be large: their sizes arrive one after the other.
    private async Task MeasureAsync(List<VaultItemRow> rows)
    {
        foreach (var row in rows.Where(r => r.Item.Stored.Length > 0))
        {
            var kb = await Task.Run(() => Quarantine.ItemKb(row.Item));
            if (rows != _items) return; // another removal is shown now
            var size = ProgramScanner.FormatSize(kb);
            row.SizeText = kb < 0 ? "" : size.Length > 0 ? size : "< 1 MB";
        }
    }

    private List<VaultItemRow> Visible()
    {
        var group = FilterFiles?.IsChecked == true ? VaultText.Files
            : FilterRegistry?.IsChecked == true ? VaultText.Registry
            : FilterSystem?.IsChecked == true ? VaultText.System
            : "";
        return group.Length == 0 ? _items.ToList() : _items.Where(i => i.Group == group).ToList();
    }

    private void Filter_Checked(object sender, RoutedEventArgs e)
    {
        if (ItemsGrid is null || _open is null) return;
        ItemsGrid.ItemsSource = Visible();
        UpdateButtons();
    }

    private void Tick_Click(object sender, RoutedEventArgs e)
    {
        var shown = Visible();
        var tick = shown.Any(i => !i.IsSelected);
        _ticking = true;
        foreach (var row in shown) row.IsSelected = tick;
        _ticking = false;
        UpdateButtons();
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        _open = null;
        _items = new();
        DetailPanel.Visibility = Visibility.Collapsed;
        ListPanel.Visibility = Visibility.Visible;
        UpdateButtons();
    }

    private void RestoreItems_Click(object sender, RoutedEventArgs e)
    {
        var chosen = _items.Where(i => i.IsSelected).Select(i => i.Item).ToList();
        if (_open is null || chosen.Count == 0) return;
        Restore(new() { (_open.Session, chosen) });
    }

    private void DeleteItems_Click(object sender, RoutedEventArgs e)
    {
        var chosen = _items.Where(i => i.IsSelected).Select(i => i.Item).ToList();
        if (_open is null || chosen.Count == 0) return;
        if (!ThemedDialog.Ask(Host, "Delete permanently?",
                Words.Count(chosen.Count, "item", "items") + " of " + _open.Name
                + " will be deleted. They cannot be recovered afterwards.",
                "Delete", "Cancel", DialogKind.Warning)) return;

        var errors = new List<string>();
        try
        {
            Quarantine.Delete(_open.Session, chosen);
        }
        catch (Exception ex)
        {
            errors.Add(ex.Message);
        }
        Reload();
        ShowDeleteErrors(errors);
    }

    // ---------- Both ----------

    private void ShowDeleteErrors(List<string> errors)
    {
        if (errors.Count > 0)
            ThemedDialog.Notify(Host, "Could not delete everything", string.Join("\n", errors.Take(5)), DialogKind.Error);
    }

    private void Restore(List<(QuarantineSession Session, IReadOnlyCollection<QuarantineItem> Items)> chosen)
    {
        var failed = 0;
        var restart = false;
        var errors = new List<string>();
        // A file whose folder is also in the vault brings the folder back with it: say so.
        var folderCameToo = chosen.Any(c => c.Session.Items.Any(f => f.IsFolder && f.Stored.Length > 0
            && !c.Items.Contains(f)
            && c.Items.Any(i => i.Stored.Length > 0
                && i.Original.StartsWith(f.Original + @"\", StringComparison.OrdinalIgnoreCase))));
        foreach (var (session, items) in chosen) // one that fails does not stop the others
        {
            try
            {
                var needsRestart = items.Any(i => i.Type is "service" or "firewall" or "path");
                failed += Quarantine.Restore(session, items);
                restart |= needsRestart;
            }
            catch (Exception ex)
            {
                errors.Add(session.Program + ": " + ex.Message);
            }
        }

        var message = errors.Count > 0 ? string.Join("\n", errors.Take(5)) : "";
        if (failed > 0)
        {
            message += (message.Length > 0 ? "\n\n" : "")
                + Words.Count(failed, "item", "items") + " could not be restored and "
                + (failed == 1 ? "is" : "are") + " still in the Safe Vault.";
        }
        var ok = message.Length == 0;
        if (ok) message = "Everything you chose is back in its place.";
        if (ok && folderCameToo) message += "\n\nThe folder that contained a chosen file came back with it.";
        if (restart) message += "\n\nRestart Windows to complete the change.";

        Reload();
        ThemedDialog.Notify(Host,
            ok ? "Restored" : errors.Count == chosen.Count ? "Restore failed" : "Partly restored",
            message,
            ok ? DialogKind.Success : errors.Count == chosen.Count ? DialogKind.Error : DialogKind.Warning);

        Restored?.Invoke();
    }
}
