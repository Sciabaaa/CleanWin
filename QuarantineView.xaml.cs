using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace CleanUninstaller;

public partial class QuarantineView : UserControl
{
    // Raised after something was restored, so that the app list is read again.
    public event Action? Restored;

    private Window? Host => Window.GetWindow(this);

    public QuarantineView()
    {
        InitializeComponent();
        UpdateButtons();
    }

    // Called each time the page is opened.
    public void Opened() => Reload();

    private void Reload()
    {
        var sessions = Quarantine.Load();
        SessionsGrid.ItemsSource = sessions;

        var size = ProgramScanner.FormatSize(Quarantine.SizeKb());
        InfoText.Text = sessions.Count == 0
            ? "The Safe Vault is empty."
            : "Items are kept for " + Quarantine.Days + " days." + (size.Length > 0 ? " Space used: " + size + "." : "")
              + (sessions.Count > 1 ? " Ctrl or Shift + click, or Select all." : "");
        UpdateButtons();
    }

    // Newest first: restoring goes back in the opposite order of the removals.
    private List<QuarantineSession> Chosen() =>
        SessionsGrid.SelectedItems.OfType<QuarantineSession>().OrderByDescending(s => s.Created).ToList();

    private void UpdateButtons()
    {
        var count = SessionsGrid.SelectedItems.Count;
        RestoreButton.IsEnabled = count > 0;
        DeleteButton.IsEnabled = count > 0;
        RestoreButton.Content = count > 1 ? "Restore " + count : "Restore";
        DeleteButton.Content = count > 1 ? "Delete " + count + " permanently" : "Delete permanently";

        var total = SessionsGrid.Items.Count;
        SelectAllButton.IsEnabled = total > 0;
        SelectAllButton.Content = total > 0 && count == total ? "Clear selection" : "Select all";
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (SessionsGrid.Items.Count > 0 && SessionsGrid.SelectedItems.Count == SessionsGrid.Items.Count)
            SessionsGrid.UnselectAll();
        else
            SessionsGrid.SelectAll();
    }

    private void SessionsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        var chosen = Chosen();
        if (chosen.Count == 0) return;

        var failed = 0;
        var restart = false;
        var errors = new List<string>();
        foreach (var session in chosen) // one that fails does not stop the others
        {
            try
            {
                var needsRestart = session.NeedsRestart || session.Items.Exists(i => i.Type == "path");
                failed += Quarantine.Restore(session);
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
        if (ok) message = "Everything is back in its place.";
        if (restart) message += "\n\nRestart Windows to complete the change.";

        Reload();
        ThemedDialog.Notify(Host,
            ok ? "Restored" : errors.Count == chosen.Count ? "Restore failed" : "Partly restored",
            message,
            ok ? DialogKind.Success : errors.Count == chosen.Count ? DialogKind.Error : DialogKind.Warning);

        Restored?.Invoke();
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var chosen = Chosen();
        if (chosen.Count == 0) return;

        var question = chosen.Count == 1
            ? "These items cannot be recovered afterwards."
            : chosen.Count + " entries (" + Words.Count(chosen.Sum(s => s.Count), "item", "items")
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
        if (errors.Count > 0)
            ThemedDialog.Notify(Host, "Could not delete everything", string.Join("\n", errors.Take(5)), DialogKind.Error);
    }
}
