using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace CleanUninstaller;

// Preinstalled apps, each with its risk. Only what the person ticks is removed.
public partial class DebloatView : UserControl
{
    private List<DebloatRow> _rows = new();
    private bool _busy;

    // Raised after apps were removed, so that the lists in the other pages are read again.
    public event Action? Removed;

    // Set by the main window: false while an uninstall is running.
    public Func<bool>? CanStart { get; set; }

    private Window? Host => Window.GetWindow(this);

    public DebloatView()
    {
        InitializeComponent();
    }

    // Called each time the page is opened.
    public async void Opened()
    {
        if (_busy) return;
        await ReloadAsync(new Dictionary<string, string>());
    }

    // errors: what went wrong last time, by package, to show it again on its line.
    private async Task ReloadAsync(Dictionary<string, string> errors)
    {
        InfoText.Text = "Preinstalled apps that Windows allows to remove.";
        AppsGrid.ItemsSource = null;
        EmptyText.Text = "Reading the apps...";
        EmptyText.Visibility = Visibility.Visible;
        _rows = new List<DebloatRow>();
        UpdateRemoveButton();
        try
        {
            _rows = await Task.Run(() => StoreApps.ScanPreinstalled());
            foreach (var row in _rows)
            {
                if (errors.TryGetValue(row.App.PackageFullName, out var error)) row.Error = error;
                row.PropertyChanged += (_, _) => UpdateRemoveButton();
            }
            AppsGrid.ItemsSource = _rows;
            InfoText.Text = "Preinstalled apps that Windows allows to remove. Their data is deleted with them "
                            + "and cannot be restored from the Safe Vault.";
            EmptyText.Text = "No removable preinstalled apps";
            EmptyText.Visibility = _rows.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        catch (Exception ex)
        {
            EmptyText.Text = ex.Message;
        }
        UpdateRemoveButton();
    }

    private void UpdateRemoveButton()
    {
        var count = _rows.Count(r => r.IsSelected);
        RemoveButton.IsEnabled = !_busy && count > 0;
        RemoveButton.Content = count == 0 ? "Remove selected" : "Remove " + count + " selected";
    }

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        var chosen = _rows.Where(r => r.IsSelected).ToList();
        if (chosen.Count == 0 || _busy) return;
        if (CanStart is not null && !CanStart())
        {
            ThemedDialog.Notify(Host, "Please wait", "An uninstall is still running. Try again when it has finished.",
                DialogKind.Warning);
            return;
        }

        var newAccounts = NewAccountsBox.IsChecked == true;
        var doubtful = chosen.Count(r => r.Risk > 1);
        var careful = chosen.Where(r => r.Risk == 3).ToList();

        var one = chosen.Count == 1;
        var message = Names(chosen)
            + "\n\n" + (one ? "Its" : "Their") + " data is deleted too. This cannot be undone from the Safe Vault."
            + (newAccounts ? "\n\nNew accounts on this PC will not get " + (one ? "it" : "them") + " either." : "")
            + (doubtful == 0 ? ""
                : one ? "\n\nIt is marked Check or Careful."
                : "\n\n" + doubtful + " of them " + (doubtful == 1 ? "is" : "are") + " marked Check or Careful.");
        if (!ThemedDialog.Ask(Host, "Remove " + Words.Count(chosen.Count, "app", "apps") + "?", message, "Remove", "Cancel",
                doubtful > 0 ? DialogKind.Warning : DialogKind.Question)) return;

        if (careful.Count > 0 && !ThemedDialog.Ask(Host, "Remove apps marked Careful?",
                string.Join("\n", careful.Take(8).Select(r => r.Name + ": " + r.Reason))
                + (careful.Count > 8 ? "\nand " + (careful.Count - 8) + " more" : "")
                + "\n\nWindows or your games may stop working properly.",
                "Remove anyway", "Cancel", DialogKind.Warning)) return;

        _busy = true;
        UpdateRemoveButton();
        AppsGrid.IsEnabled = false;
        NewAccountsBox.IsEnabled = false;
        try
        {
            var removed = new List<InstalledProgram>();
            var errors = new Dictionary<string, string>();
            for (var i = 0; i < chosen.Count; i++)
            {
                var row = chosen[i];
                InfoText.Text = "Removing " + row.Name + " (" + (i + 1) + " of " + chosen.Count + ")...";
                var (error, gone) = await Task.Run(() =>
                {
                    var result = StoreApps.RemovePreinstalled(row, newAccounts, out var done);
                    return (result, done);
                });
                if (gone) removed.Add(row.App);
                if (error.Length > 0) errors[row.App.PackageFullName] = error;
            }

            InfoText.Text = "Searching for what was left behind...";
            var residues = await Task.Run(() =>
            {
                var installed = ProgramScanner.Scan();
                return removed.SelectMany(app => ResidueScanner.ScanStoreApp(app, installed))
                    .GroupBy(r => r.Location, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First())
                    .ToList();
            });

            ThemedDialog.Notify(Host, errors.Count == 0 ? "Apps removed" : "Not everything was removed",
                removed.Count + " removed"
                    + (errors.Count == 0 ? "." : ", " + errors.Count + " with problems:\n\n"
                        + string.Join("\n", errors.Values.Take(4))),
                errors.Count == 0 ? DialogKind.Success : DialogKind.Warning);

            if (residues.Count > 0)
                ResultWindow.Present(Host, new InstalledProgram { Name = "Bloatware" }, residues, expert: true,
                    title: "Leftovers of the removed apps");

            await ReloadAsync(errors);
        }
        catch (Exception ex)
        {
            ThemedDialog.Notify(Host, "Removal stopped", ex.Message, DialogKind.Error);
            await ReloadAsync(new Dictionary<string, string>());
        }
        finally
        {
            _busy = false;
            AppsGrid.IsEnabled = true;
            NewAccountsBox.IsEnabled = true;
            UpdateRemoveButton();
            Removed?.Invoke();
        }
    }

    private static string Names(List<DebloatRow> rows) =>
        string.Join(", ", rows.Take(10).Select(r => r.Name))
        + (rows.Count > 10 ? " and " + (rows.Count - 10) + " more" : "") + ".";
}
