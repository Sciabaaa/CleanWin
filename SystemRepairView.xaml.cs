using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace CleanUninstaller;

// "System Repair": runs the health checks one after the other, with one click.
public partial class SystemRepairView : UserControl
{
    private readonly List<RepairStep> _steps = RepairEngine.CreateSteps();
    private readonly StringBuilder _log = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private CancellationTokenSource? _cts;
    private bool _running;
    private bool _resetting;

    // Set by the main window: false while an uninstall or another heavy job is running.
    public Func<bool> CanStart { get; set; } = () => true;

    public bool IsRunning => _running || _resetting;

    private Window? Host => Window.GetWindow(this);

    // Used when the window closes: ends DISM, SFC or CHKDSK that are running.
    public void Stop() => _cts?.Cancel();

    public SystemRepairView()
    {
        InitializeComponent();
        ItemsGrid.ItemsSource = _steps;
        _clock.Tick += (_, _) =>
        {
            foreach (var step in _steps) step.Tick();
        };
        UpdateTotal();
    }

    // Called each time the page is opened. Nothing starts by itself: the person presses the button.
    public void Opened() => UpdateTotal();

    private void Check_Click(object sender, RoutedEventArgs e) => UpdateTotal();

    private void All_Click(object sender, RoutedEventArgs e)
    {
        if (IsRunning) return;
        var all = _steps.All(s => s.Selected);
        foreach (var step in _steps) step.Selected = !all;
        UpdateTotal();
    }

    private void UpdateTotal()
    {
        var chosen = _steps.Count(s => s.Selected);
        if (!IsRunning)
        {
            TotalText.Text = chosen == 0 ? "Nothing selected" : Words.Count(chosen, "check", "checks") + " selected";
            StartButton.Content = "Start check";
        }
        AllButton.Content = _steps.All(s => s.Selected) ? "Clear selection" : "Select all";

        StartButton.IsEnabled = true;
        AllButton.IsEnabled = !IsRunning;
        ResetButton.IsEnabled = !IsRunning;
        PassBox.IsEnabled = !IsRunning;
        LogButton.IsEnabled = _log.Length > 0;
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_running)
        {
            // The same button stops the run.
            if (ThemedDialog.Ask(Host, "Stop the check?",
                    "The check that is running will be stopped. Windows' own tools can be stopped safely.",
                    "Stop", "Keep going", DialogKind.Question))
                _cts?.Cancel();
            return;
        }
        if (_resetting) return;

        if (!CanStart())
        {
            ThemedDialog.Notify(Host, "Another job is running",
                "Wait until the uninstall or the cleaning in progress is finished, then start the check.", DialogKind.Info);
            return;
        }

        var chosen = _steps.Where(s => s.Selected).ToList();
        if (chosen.Count == 0)
        {
            ThemedDialog.Notify(Host, "Nothing selected", "Tick the checks you want to run.", DialogKind.Question);
            return;
        }

        var heavy = chosen.Any(s => s.Id is "dism-scan" or "dism-restore" or "sfc" or "chkdsk");
        if (heavy && !ThemedDialog.Ask(Host, "Start the check?",
                "The selected checks can take a while (several minutes) and use the disk heavily. "
                + "Your files are not touched. Keep the PC on and close heavy apps or games.",
                "Start", "Cancel", DialogKind.Question)) return;

        await RunAsync(chosen);
    }

    private async Task RunAsync(List<RepairStep> chosen)
    {
        _running = true;
        RepairEngine.Busy = true;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        foreach (var step in _steps) step.Reset(step.Selected);
        _log.Clear();
        var passes = PassBox.SelectedIndex + 1;
        var ctx = new RepairContext { SfcPasses = passes, LogText = _log };
        ctx.Log("System Repair started: " + Words.Count(chosen.Count, "check", "checks") + ", up to "
                + Words.Count(passes, "SFC pass", "SFC passes"));

        StartButton.Content = "Stop";
        TotalBar.Visibility = Visibility.Visible;
        TotalBar.Value = 0;
        UpdateTotal();
        _clock.Start();

        var done = 0;
        var stopped = false;
        try
        {
            foreach (var step in chosen)
            {
                ct.ThrowIfCancellationRequested();
                StatusText.Text = step.Name + "...";
                TotalText.Text = "Check " + (done + 1) + " of " + chosen.Count;
                step.Start();

                var current = step;
                var progress = new Progress<double>(p => current.Percent = p);
                var result = await Task.Run(() => RepairEngine.RunAsync(current, ctx, progress, ct), ct);

                step.Finish(result.State, result.Detail);
                ctx.Log("Result: " + step.StateText + " - " + result.Detail);
                done++;
                TotalBar.Value = (double)done / chosen.Count;
            }
        }
        catch (OperationCanceledException)
        {
            stopped = true;
            ctx.Log("Stopped by the user.");
            foreach (var step in _steps)
            {
                if (step.State == RepairState.Running) step.Finish(RepairState.Stopped, "Stopped");
                else if (step.State == RepairState.Waiting) step.Finish(RepairState.Stopped, "Not run");
            }
        }
        catch (Exception ex)
        {
            ctx.Log("Unexpected error: " + ex.Message);
            foreach (var step in _steps.Where(s => s.State is RepairState.Running or RepairState.Waiting))
                step.Finish(RepairState.Failed, ex.Message);
        }

        _clock.Stop();
        _cts.Dispose();
        _cts = null;
        _running = false;
        RepairEngine.Busy = false;
        TotalBar.Visibility = Visibility.Collapsed;
        StatusText.Text = "";
        ctx.Log("System Repair ended.");
        UpdateTotal();

        ShowSummary(chosen, stopped);
    }

    private void ShowSummary(List<RepairStep> chosen, bool stopped)
    {
        var ok = chosen.Count(s => s.State == RepairState.Passed);
        var fixedCount = chosen.Count(s => s.State == RepairState.Fixed);
        var attention = chosen.Count(s => s.State == RepairState.Attention);
        var problems = chosen.Count(s => s.State is RepairState.Problem or RepairState.Failed);

        var lines = new List<string>();
        if (ok > 0) lines.Add("· " + ok + " OK");
        if (fixedCount > 0) lines.Add("· " + fixedCount + " repaired");
        if (attention > 0) lines.Add("· " + attention + " to check");
        if (problems > 0) lines.Add("· " + problems + " with problems");
        var text = string.Join("\n", lines);
        if (problems + attention > 0) text += "\n\nRead the line under each check for what to do. \"Copy log\" copies the full details.";
        TotalText.Text = (stopped ? "Stopped · " : "") + string.Join(" · ", lines.Select(l => l.TrimStart('·', ' ')));

        var kind = problems > 0 ? DialogKind.Warning : attention > 0 ? DialogKind.Info : DialogKind.Success;
        ThemedDialog.Notify(Host, stopped ? "Check stopped" : "Check finished",
            text.Length == 0 ? "Nothing was run." : text, kind);
    }

    private void Log_Click(object sender, RoutedEventArgs e)
    {
        if (_log.Length == 0) return;
        try
        {
            Clipboard.SetText(_log.ToString());
            ThemedDialog.Notify(Host, "Log copied", "The log is in the clipboard. Paste it in a text file or a message.", DialogKind.Success);
        }
        catch (Exception ex)
        {
            ThemedDialog.Notify(Host, "Could not copy", ex.Message, DialogKind.Error);
        }
    }

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (IsRunning) return;
        if (!CanStart())
        {
            ThemedDialog.Notify(Host, "Another job is running",
                "Wait until the uninstall or the cleaning in progress is finished.", DialogKind.Info);
            return;
        }

        if (!ThemedDialog.Ask(Host, "Reset Windows Update?",
                "Use this when updates fail again and again.\n\n"
                + "· The update services are stopped for a moment.\n"
                + "· The folders SoftwareDistribution and catroot2 are renamed (\".bak\" and the time), not deleted.\n"
                + "· The services start again.\n\n"
                + "The update history stays. Windows rebuilds the renamed folders on its own. You can delete the \".bak\" folders later to free space.",
                "Reset", "Cancel", DialogKind.Warning)) return;

        _resetting = true;
        RepairEngine.Busy = true;
        StatusText.Text = "Resetting Windows Update...";
        UpdateTotal();

        (bool Ok, string Text) result;
        try
        {
            result = await Task.Run(() => RepairEngine.ResetWindowsUpdateAsync());
        }
        catch (Exception ex)
        {
            result = (false, ex.Message);
        }

        _resetting = false;
        RepairEngine.Busy = false;
        StatusText.Text = "";
        _log.AppendLine("[" + DateTime.Now.ToString("HH:mm:ss") + "] Reset Windows Update: " + result.Text);
        UpdateTotal();
        ThemedDialog.Notify(Host, result.Ok ? "Windows Update reset" : "Reset not complete", result.Text,
            result.Ok ? DialogKind.Success : DialogKind.Warning);
    }
}
