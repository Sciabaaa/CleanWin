using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace CleanUninstaller;

// "Temp files": temporary files, caches, logs and crash dumps, with the size of each kind.
public partial class TempView : UserControl
{
    private List<TempCategory> _items = new();
    private bool _busy;

    // Set by the main window: false while an uninstall is running.
    public Func<bool>? CanStart { get; set; }

    private Window? Host => Window.GetWindow(this);

    public TempView()
    {
        InitializeComponent();
    }

    // Called each time the page is opened.
    public void Opened()
    {
        if (!_busy) _ = ScanAsync();
    }

    private void Rescan_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy) _ = ScanAsync();
    }

    private async Task ScanAsync()
    {
        _busy = true;
        CleanButton.IsEnabled = false;
        StatusText.Text = "Measuring...";

        // Keep the choices made so far.
        var chosen = _items.ToDictionary(i => i.Name, i => i.Selected);
        _items = TempCleaner.Categories();
        foreach (var item in _items)
            if (chosen.TryGetValue(item.Name, out var value)) item.Selected = value;
        ItemsGrid.ItemsSource = _items;
        UpdateTotal();

        try
        {
            await Task.Run(() => Parallel.ForEach(_items, new ParallelOptions { MaxDegreeOfParallelism = 4 },
                item =>
                {
                    TempCleaner.Measure(item);
                }));
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not measure: " + ex.Message;
        }

        _busy = false;
        CleanButton.IsEnabled = true;
        StatusText.Text = "";
        UpdateTotal();
    }

    private void Check_Click(object sender, RoutedEventArgs e) => UpdateTotal();

    private void All_Click(object sender, RoutedEventArgs e)
    {
        var all = _items.All(i => i.Selected);
        foreach (var item in _items) item.Selected = !all;
        UpdateTotal();
    }

    private void UpdateTotal()
    {
        var chosen = _items.Where(i => i.Selected).ToList();
        var size = chosen.Sum(i => i.Size);
        TotalText.Text = chosen.Count == 0 ? "Nothing selected"
            : Words.Count(chosen.Count, "kind", "kinds") + " selected · " + TempCleaner.Format(size);
        AllButton.Content = _items.Count > 0 && _items.All(i => i.Selected) ? "Clear selection" : "Select all";
        CleanButton.Content = chosen.Count == 0 ? "Clean" : "Clean " + TempCleaner.Format(size);
    }

    private async void Clean_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (WingetEngine.Busy)
        {
            ThemedDialog.Notify(Host, "Apps are being installed",
                "Wait until Install & Update has finished: cleaning now could remove the installers it is using.", DialogKind.Info);
            return;
        }
        if (RepairEngine.Busy)
        {
            ThemedDialog.Notify(Host, "Repair is running",
                "Wait until the check is finished: cleaning now could remove the logs it is writing.", DialogKind.Info);
            return;
        }
        if (CanStart is not null && !CanStart())
        {
            ThemedDialog.Notify(Host, "Please wait",
                "An uninstall is still running, and its uninstaller may be using temporary files. Try again when it has finished.",
                DialogKind.Info);
            return;
        }
        var chosen = _items.Where(i => i.Selected).ToList();
        if (chosen.Count == 0)
        {
            ThemedDialog.Notify(Host, "Nothing selected", "Tick what you want to clean.", DialogKind.Question);
            return;
        }

        var message = string.Join("\n", chosen.Select(i => "· " + i.Name + " (" + i.SizeText + ")"))
            + (chosen.Any(i => i.IsRecycleBin) ? "\n\nThe Recycle Bin will be emptied for good." : "")
            + "\n\nThese files are removed permanently.";
        if (!ThemedDialog.Ask(Host, "Clean " + TempCleaner.Format(chosen.Sum(i => i.Size)) + "?", message,
                "Clean", "Cancel", DialogKind.Question)) return;

        _busy = true;
        CleanButton.IsEnabled = false;
        StatusText.Text = "Cleaning...";
        long freed = 0;
        var skipped = 0;
        try
        {
            await Task.Run(() =>
            {
                foreach (var item in chosen)
                {
                    freed += TempCleaner.Clean(item, out var left);
                    skipped += left;
                }
            });
        }
        catch (Exception ex)
        {
            ThemedDialog.Notify(Host, "Cleaning stopped", ex.Message, DialogKind.Error);
        }

        _busy = false;
        CleanButton.IsEnabled = true;
        await ScanAsync();
        StatusText.Text = TempCleaner.Format(freed) + " freed";

        var text = TempCleaner.Format(freed) + " freed.";
        if (skipped > 0) text += "\n\n" + Words.Count(skipped, "item was", "items were")
            + " left because " + (skipped == 1 ? "it is" : "they are") + " in use or protected. Close the apps and clean again if you want.";
        ThemedDialog.Notify(Host, "Cleanup finished", text, DialogKind.Success);
    }
}
