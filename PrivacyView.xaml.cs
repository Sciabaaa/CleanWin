using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace CleanUninstaller;

// "Privacy": protections with a switch each, and three ready-made sets.
public partial class PrivacyView : UserControl
{
    private const string All = "All";
    private const string Restart = "Some changes take effect after you sign out or restart.";

    private readonly PrivacyEngine _engine = new(new PrivacyWindows());
    private List<PrivacyRow> _rows = new();
    private string _group = All;
    private bool _busy;

    private Window? Host => Window.GetWindow(this);

    public PrivacyView()
    {
        InitializeComponent();
        foreach (var name in new[] { All }.Concat(PrivacyCatalog.Groups))
        {
            var chip = new RadioButton
            {
                Content = name,
                GroupName = "PrivacyGroup",
                IsChecked = name == All,
                Style = (Style)FindResource("Segment"),
            };
            chip.Checked += (_, _) => { _group = name; Show(); Scroller.ScrollToTop(); };
            Chips.Children.Add(chip);
        }
    }

    // Called each time the page is opened: the switches show how Windows is now.
    public async void Opened()
    {
        if (_busy) return;
        _busy = true;
        SetEnabled(false);
        if (_rows.Count == 0)
        {
            EmptyText.Text = "Reading the settings...";
            EmptyText.Visibility = Visibility.Visible;
        }
        try
        {
            var expert = AppSettings.Current.ExpertMode;
            _rows = await Task.Run(() => PrivacyCatalog.All.Select(t => ReadRow(t, expert)).ToList());
            Show();
        }
        catch (Exception ex)
        {
            EmptyText.Text = "Could not read the settings: " + ex.Message;
            EmptyText.Visibility = Visibility.Visible;
        }
        finally
        {
            _busy = false;
            SetEnabled(true);
        }
    }

    private PrivacyRow ReadRow(PrivacyTweak tweak, bool expert)
    {
        var row = new PrivacyRow { Tweak = tweak, ExpertMode = expert };
        Read(row);
        return row;
    }

    private void Read(PrivacyRow row)
    {
        row.Available = _engine.IsAvailable(row.Tweak);
        row.IsOn = _engine.IsOn(row.Tweak);
        row.ChangedByUs = _engine.ChangedByUs(row.Tweak);
    }

    private void SetEnabled(bool enabled) => Scroller.IsEnabled = SafeButton.IsEnabled =
        BalancedButton.IsEnabled = StrictButton.IsEnabled = UndoButton.IsEnabled = enabled;

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => Show();

    // The list and every number that depends on it.
    private void Show()
    {
        var text = SearchBox.Text.Trim();
        var shown = _rows.Where(r => (_group == All || r.Tweak.Group == _group) && r.Matches(text)).ToList();
        GroupList.ItemsSource = PrivacyCatalog.Groups
            .Select(g => new PrivacyGroup { Name = g, Rows = shown.Where(r => r.Tweak.Group == g).ToList() })
            .Where(g => g.Rows.Count > 0)
            .ToList();
        EmptyText.Text = "Nothing matches your search";
        EmptyText.Visibility = _rows.Count > 0 && shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowNumbers();
    }

    // Counts and buttons; the list itself stays, so switches and scroll position do not jump.
    private void ShowNumbers()
    {
        if (_rows.Count == 0) return;
        foreach (var group in (GroupList.ItemsSource as IEnumerable<PrivacyGroup>) ?? Array.Empty<PrivacyGroup>())
            group.Recount();

        StatusText.Text = _rows.Count(r => r.IsOn) + " of " + _rows.Count(r => r.Available) + " protections on";
        Preset(SafeButton, SafeCount, 1);
        Preset(BalancedButton, BalancedCount, 2);
        Preset(StrictButton, StrictCount, 3);

        var changed = _rows.Count(r => r.ChangedByUs);
        UndoButton.Content = changed > 0 ? "Undo CleanWin changes (" + changed + ")" : "Undo CleanWin changes";
        UndoButton.IsEnabled = changed > 0 && !_busy;
    }

    private List<PrivacyRow> InPreset(int level) => _rows.Where(r => r.Available && r.Tweak.Risk <= level).ToList();

    private void Preset(Button button, TextBlock count, int level)
    {
        var rows = InPreset(level);
        var on = rows.Count(r => r.IsOn);
        count.Text = on + " of " + rows.Count + " on";
        var locked = level >= 3 && !AppSettings.Current.ExpertMode;
        button.Content = on == rows.Count ? "Applied  ✓" : locked ? "Expert mode only" : "Apply";
        button.IsEnabled = on < rows.Count && !locked && !_busy;
    }

    private async void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || sender is not Button button) return;
        var level = button == SafeButton ? 1 : button == BalancedButton ? 2 : 3;
        var name = level == 1 ? "Essential" : level == 2 ? "Balanced" : "Strict";
        var rows = InPreset(level).Where(r => !r.IsOn).ToList();
        if (rows.Count == 0) return;

        var message = Words.Count(rows.Count, "protection", "protections") + " will be switched on:\n\n"
            + string.Join("\n", rows.Take(9).Select(r => "· " + r.Name))
            + (rows.Count > 9 ? "\n... and " + (rows.Count - 9) + " more" : "");
        var effects = rows.Where(r => r.Tweak.Risk >= 2).OrderByDescending(r => r.Tweak.Risk).ToList();
        if (effects.Count > 0)
        {
            message += "\n\nWhat may stop working:\n"
                + string.Join("\n", effects.Take(8).Select(r => "· " + r.Tweak.Effect))
                + (effects.Count > 8 ? "\n... see the list for the rest" : "");
        }
        if (!ThemedDialog.Ask(Host, "Apply the " + name + " preset?", message, "Apply", "Cancel",
                level >= 3 ? DialogKind.Warning : DialogKind.Question)) return;

        await ChangeAsync(rows, on: true, name + " preset applied");
    }

    private async void Undo_Click(object sender, RoutedEventArgs e)
    {
        var rows = _rows.Where(r => r.ChangedByUs).ToList();
        if (_busy || rows.Count == 0) return;
        if (!ThemedDialog.Ask(Host, "Undo CleanWin changes?",
                Words.Count(rows.Count, "setting goes", "settings go")
                + " back to how they were before you changed them here.", "Undo", "Cancel", DialogKind.Question)) return;

        await ChangeAsync(rows, on: false, "Previous settings restored");
    }

    private async void Switch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: PrivacyRow row }) return;
        var want = row.IsOn; // already updated by the binding
        if (_busy || (want && row.Locked))
        {
            row.IsOn = !want;
            return;
        }

        // Only the red ones ask first: the others say in their line what they do.
        if (want && row.Tweak.Risk >= 3
            && !ThemedDialog.Ask(Host, row.Name + "?", row.Tweak.Effect + "\n\nYou can switch it off again here.",
                "Switch on", "Cancel", DialogKind.Warning))
        {
            row.IsOn = false;
            return;
        }

        await ChangeAsync(new List<PrivacyRow> { row }, want, row.Name + (want ? ": on" : ": off"));
    }

    private async Task ChangeAsync(List<PrivacyRow> rows, bool on, string done)
    {
        _busy = true;
        SetEnabled(false);
        RestartText.Text = "Applying...";
        var failed = new List<string>();
        try
        {
            await Task.Run(() =>
            {
                foreach (var row in rows) // one that fails does not stop the others
                {
                    try
                    {
                        if (on) _engine.TurnOn(row.Tweak);
                        else _engine.TurnOff(row.Tweak);
                    }
                    catch (Exception ex)
                    {
                        failed.Add(row.Name + ": " + ex.Message);
                    }
                }
            });
        }
        finally
        {
            // What the switches show is what Windows says now, also after a failure.
            foreach (var row in _rows)
            {
                try { Read(row); }
                catch (Exception ex) { failed.Add(row.Name + ": " + ex.Message); }
            }
            _busy = false;
            SetEnabled(true);
            ShowNumbers();
        }

        RestartText.Text = failed.Count < rows.Count ? done + ". " + Restart : "";
        if (failed.Count > 0)
            ThemedDialog.Notify(Host, "Some changes were not made",
                string.Join("\n", failed.Take(6)), DialogKind.Error);
    }
}
