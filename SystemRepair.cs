using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace CleanUninstaller;

public enum RepairState { Waiting, Running, Passed, Fixed, Attention, Problem, Failed, Skipped, Stopped }

// One check of the "System Repair" page, with everything the list shows for it.
public sealed class RepairStep : INotifyPropertyChanged
{
    private bool _selected = true;
    private RepairState _state = RepairState.Waiting;
    private string _detail = "";
    private double _percent;
    private readonly Stopwatch _clock = new();

    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool Selected
    {
        get => _selected;
        set { _selected = value; Raise(nameof(Selected)); }
    }

    public RepairState State => _state;

    public double Percent
    {
        get => _percent;
        set { _percent = value; Raise(nameof(Info)); }
    }

    public string StateText => _state switch
    {
        RepairState.Waiting => "Waiting",
        RepairState.Running => "Running",
        RepairState.Passed => "OK",
        RepairState.Fixed => "Repaired",
        RepairState.Attention => "Check",
        RepairState.Problem => "Problem",
        RepairState.Failed => "Could not run",
        RepairState.Skipped => "Skipped",
        _ => "Stopped",
    };

    // The dot in the list: green is fine, yellow needs a look, red is a problem.
    public string StateColor => _state switch
    {
        RepairState.Passed or RepairState.Fixed => Palette.Green,
        RepairState.Attention => Palette.Yellow,
        RepairState.Problem or RepairState.Failed => Palette.Red,
        RepairState.Running => Palette.Blue,
        _ => "#C9C9CF",
    };

    // The line under the state: progress while it runs, the result when it is over.
    public string Info => _state == RepairState.Running ? RunningText() : _detail;

    public string TimeText
    {
        get
        {
            if (_state == RepairState.Waiting || _state == RepairState.Skipped) return "";
            var e = _clock.Elapsed;
            return (int)e.TotalMinutes + ":" + e.Seconds.ToString("00", CultureInfo.InvariantCulture);
        }
    }

    private string RunningText()
    {
        var e = _clock.Elapsed;
        var time = (int)e.TotalMinutes + ":" + e.Seconds.ToString("00", CultureInfo.InvariantCulture);
        return _percent > 0
            ? "Running · " + _percent.ToString("0", CultureInfo.InvariantCulture) + "% · " + time
            : "Running · " + time;
    }

    public void Reset(bool selected)
    {
        _clock.Reset();
        _percent = 0;
        if (selected)
        {
            _state = RepairState.Waiting;
            _detail = "";
        }
        else
        {
            _state = RepairState.Skipped;
            _detail = "Not selected";
        }
        Raise(string.Empty);
    }

    public void Start()
    {
        _clock.Restart();
        _percent = 0;
        _state = RepairState.Running;
        _detail = "";
        Raise(string.Empty);
    }

    public void Finish(RepairState state, string detail)
    {
        _clock.Stop();
        _percent = 0;
        _state = state;
        _detail = detail;
        Raise(string.Empty);
    }

    // Called every second while it runs, so the time moves.
    public void Tick()
    {
        if (_state != RepairState.Running) return;
        Raise(nameof(Info));
        Raise(nameof(TimeText));
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

internal sealed class RepairContext
{
    public required int SfcPasses { get; init; }
    public required StringBuilder LogText { get; init; }

    // DISM: was the component store looked at, and did that find damage?
    public bool DismChecked { get; set; }
    public bool NeedsRestore { get; set; }

    public void Log(string line) =>
        LogText.AppendLine("[" + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "] " + line);
}

internal readonly record struct StepResult(RepairState State, string Detail);

// "System Repair": Windows' own health tools (DISM, SFC, CHKDSK and a few readings), one after the other.
// Nothing here deletes the user's files. DISM and SFC repair only through Windows itself;
// CHKDSK only reports; the Windows Update reset renames folders and keeps them.
internal static class RepairEngine
{
    // True while a check or a reset is running: other heavy jobs (uninstalls, cleaning) wait.
    public static volatile bool Busy;

    public static List<RepairStep> CreateSteps() => new()
    {
        new RepairStep { Id = "disks", Name = "Disk health",
            Description = "Reads the health status of each drive and the free space on the system drive." },
        new RepairStep { Id = "update", Name = "Windows Update health",
            Description = "Checks the update services, a pending restart and failed installs in the last 30 days." },
        new RepairStep { Id = "events", Name = "Recent system errors",
            Description = "Looks for serious disk and file system errors in the last 7 days." },
        new RepairStep { Id = "dism-check", Name = "DISM · quick check",
            Description = "Asks Windows whether its component store is damaged." },
        new RepairStep { Id = "dism-scan", Name = "DISM · deep scan",
            Description = "Scans the component store for damage. This can take several minutes." },
        new RepairStep { Id = "dism-restore", Name = "DISM · repair",
            Description = "Repairs the component store, only if damage was found." },
        new RepairStep { Id = "sfc", Name = "SFC · system files",
            Description = "Checks the protected Windows files and repairs them. Repeated while it keeps repairing." },
        new RepairStep { Id = "chkdsk", Name = "CHKDSK · disk scan",
            Description = "Scans every NTFS disk while Windows runs. It reports errors but changes nothing." },
    };

    public static async Task<StepResult> RunAsync(RepairStep step, RepairContext ctx,
                                                  IProgress<double> percent, CancellationToken ct)
    {
        ctx.Log("=== " + step.Name + " ===");
        try
        {
            return step.Id switch
            {
                "disks" => await DisksAsync(ctx, ct),
                "update" => await UpdateHealthAsync(ctx, ct),
                "events" => await EventsAsync(ctx, ct),
                "dism-check" => await DismCheckAsync(ctx, ct),
                "dism-scan" => await DismScanAsync(ctx, percent, ct),
                "dism-restore" => await DismRestoreAsync(ctx, percent, ct),
                "sfc" => await SfcAsync(ctx, percent, ct),
                "chkdsk" => await ChkdskAsync(ctx, ct),
                _ => new StepResult(RepairState.Failed, "Unknown check"),
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            ctx.Log("Error: " + ex.Message);
            return new StepResult(RepairState.Failed, "Could not run: " + ex.Message);
        }
    }

    // ---------- Running Windows' tools ----------

    private sealed record ToolResult(int Code, string Output);

    private static string System32(string file) => Path.Combine(Environment.SystemDirectory, file);

    private static readonly Regex PercentRx = new(@"(\d{1,3}(?:[.,]\d)?)\s*%", RegexOptions.Compiled);

    private static readonly Lazy<Encoding> Oem = new(() =>
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        catch
        {
            return Encoding.UTF8;
        }
    });

    // Starts a tool without a window and collects what it writes. On cancel the whole process tree is ended.
    // percent: DISM and SFC write their progress as "45.0%" or "45% complete", in any language.
    private static async Task<ToolResult> RunToolAsync(string exe, IEnumerable<string> arguments, Encoding? encoding,
                                                       IProgress<double>? percent, CancellationToken ct)
    {
        var start = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = encoding ?? Oem.Value,
            StandardErrorEncoding = encoding ?? Oem.Value,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        ct.ThrowIfCancellationRequested();
        using var process = Process.Start(start)
                            ?? throw new IOException(Path.GetFileName(exe) + " did not start");
        using var killer = ct.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); }
            catch { /* it has already ended */ }
        });

        var output = new StringBuilder();

        async Task Pump(StreamReader reader)
        {
            var buffer = new char[2048];
            while (true)
            {
                var n = await reader.ReadAsync(buffer, 0, buffer.Length);
                if (n == 0) break;
                var chunk = new string(buffer, 0, n);
                lock (output) output.Append(chunk);

                if (percent is null) continue;
                var found = PercentRx.Matches(chunk);
                if (found.Count == 0) continue;
                var text = found[found.Count - 1].Groups[1].Value.Replace(',', '.');
                if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value <= 100)
                    percent.Report(value);
            }
        }

        var pumps = Task.WhenAll(Pump(process.StandardOutput), Pump(process.StandardError));
        await process.WaitForExitAsync(CancellationToken.None);
        await pumps;
        ct.ThrowIfCancellationRequested();

        string all;
        lock (output) all = output.ToString();
        return new ToolResult(process.ExitCode, all);
    }

    // The script goes in encoded, so no quote or special character can be misread.
    private static Task<ToolResult> PowerShellAsync(string script, CancellationToken ct)
    {
        var full = "[Console]::OutputEncoding = [Text.Encoding]::UTF8; $ProgressPreference = 'SilentlyContinue'; "
                   + "$ErrorActionPreference = 'Stop'; " + script;
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(full));
        var exe = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        return RunToolAsync(exe,
            new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", encoded },
            Encoding.UTF8, null, ct);
    }

    // The tool's own words go to the log. Progress bars are left out.
    private static void AppendOutput(RepairContext ctx, string tool, ToolResult result)
    {
        ctx.Log(tool + " ended with exit code " + result.Code);
        foreach (var raw in result.Output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.TrimEnd();
            if (line.Trim().Length == 0) continue;
            if (line.Contains('%') && line.Length < 110) continue;
            ctx.LogText.AppendLine("    " + line);
        }
    }

    private static string Hex(int code) => "0x" + unchecked((uint)code).ToString("X8", CultureInfo.InvariantCulture);

    private static int Rank(RepairState state) => state switch
    {
        RepairState.Failed => 5,
        RepairState.Problem => 4,
        RepairState.Attention => 3,
        RepairState.Fixed => 2,
        RepairState.Passed => 1,
        _ => 0,
    };

    private static RepairState Worse(RepairState a, RepairState b) => Rank(b) > Rank(a) ? b : a;

    // ---------- DISM ----------

    // Healthy, Repairable or NonRepairable: the words Windows itself uses, the same in every language.
    private static async Task<string?> DismStateAsync(RepairContext ctx, CancellationToken ct)
    {
        var r = await PowerShellAsync(
            "Repair-WindowsImage -Online -CheckHealth | ForEach-Object { 'STATE=' + $_.ImageHealthState }", ct);
        AppendOutput(ctx, "PowerShell", r);
        var m = Regex.Match(r.Output, @"STATE=(\w+)");
        return m.Success ? m.Groups[1].Value : null;
    }

    private static StepResult FromDismState(string? state, RepairContext ctx, string healthyText)
    {
        switch (state)
        {
            case "Healthy":
                ctx.NeedsRestore = false;
                return new StepResult(RepairState.Passed, healthyText);
            case "Repairable":
                ctx.NeedsRestore = true;
                return new StepResult(RepairState.Problem,
                    "Damage found in the component store. It can be repaired in the DISM repair step.");
            case "NonRepairable":
                ctx.NeedsRestore = true;
                return new StepResult(RepairState.Problem,
                    "Damage found that Windows cannot repair on its own. The DISM repair step will still try.");
            default:
                return new StepResult(RepairState.Failed, "Windows did not report the health of its component store.");
        }
    }

    private static async Task<StepResult> DismCheckAsync(RepairContext ctx, CancellationToken ct)
    {
        ctx.DismChecked = true;
        var state = await DismStateAsync(ctx, ct);
        return FromDismState(state, ctx, "The component store is healthy.");
    }

    private static async Task<StepResult> DismScanAsync(RepairContext ctx, IProgress<double> percent, CancellationToken ct)
    {
        ctx.DismChecked = true;
        var r = await RunToolAsync(System32("dism.exe"),
            new[] { "/Online", "/Cleanup-Image", "/ScanHealth" }, null, percent, ct);
        AppendOutput(ctx, "DISM", r);
        if (r.Code != 0)
            return new StepResult(RepairState.Failed, "DISM stopped with error " + Hex(r.Code) + ". The log has the details.");

        var state = await DismStateAsync(ctx, ct);
        return FromDismState(state, ctx, "The scan found no damage.");
    }

    private static async Task<StepResult> DismRestoreAsync(RepairContext ctx, IProgress<double> percent, CancellationToken ct)
    {
        if (ctx.DismChecked && !ctx.NeedsRestore)
            return new StepResult(RepairState.Skipped, "Not needed: no damage was found.");

        var r = await RunToolAsync(System32("dism.exe"),
            new[] { "/Online", "/Cleanup-Image", "/RestoreHealth" }, null, percent, ct);
        AppendOutput(ctx, "DISM", r);
        if (r.Code != 0)
            return new StepResult(RepairState.Failed,
                "DISM could not repair (error " + Hex(r.Code) + "). It may need a connection to Windows Update.");

        var state = await DismStateAsync(ctx, ct);
        switch (state)
        {
            case "Healthy":
                ctx.NeedsRestore = false;
                return new StepResult(RepairState.Fixed, "The component store was repaired.");
            case null:
                ctx.NeedsRestore = false;
                return new StepResult(RepairState.Fixed, "DISM finished the repair. Windows did not confirm the result.");
            default:
                return new StepResult(RepairState.Problem, "The component store is still damaged after the repair.");
        }
    }

    // ---------- SFC ----------

    private static string CbsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Logs", "CBS", "CBS.log");

    private static long CbsLength()
    {
        try { return new FileInfo(CbsPath).Length; }
        catch { return 0; }
    }

    // SFC's own words change with the language of Windows. Its log (CBS.log) is always the same.
    private static (int Unrepairable, int Repaired, bool Read) ReadCbs(long from)
    {
        try
        {
            using var stream = new FileStream(CbsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length < from) from = 0; // the log was rolled over meanwhile
            stream.Seek(from, SeekOrigin.Begin);
            using var reader = new StreamReader(stream, Encoding.UTF8);

            var cannot = new HashSet<string>();
            var repaired = new HashSet<string>();
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                if (!line.Contains("[SR]", StringComparison.Ordinal)) continue;

                var a = line.IndexOf("Cannot repair member file", StringComparison.Ordinal);
                if (a >= 0)
                {
                    cannot.Add(line.Substring(a));
                    continue;
                }
                var b = line.IndexOf("Repairing corrupted file", StringComparison.Ordinal);
                if (b >= 0) repaired.Add(line.Substring(b));
            }
            return (cannot.Count, repaired.Count, true);
        }
        catch
        {
            return (0, 0, false);
        }
    }

    private static async Task<StepResult> SfcAsync(RepairContext ctx, IProgress<double> percent, CancellationToken ct)
    {
        var repairedTotal = 0;
        var passes = Math.Clamp(ctx.SfcPasses, 1, 3);

        for (var pass = 1; pass <= passes; pass++)
        {
            ctx.Log("SFC pass " + pass + " of at most " + passes);
            percent.Report(0);
            var before = CbsLength();

            // sfc.exe writes its text as UTF-16 when it is not shown in a console.
            var r = await RunToolAsync(System32("sfc.exe"), new[] { "/scannow" }, Encoding.Unicode, percent, ct);
            AppendOutput(ctx, "SFC", r);

            var (cannot, repaired, read) = ReadCbs(before);
            ctx.Log("CBS.log: " + cannot + " file(s) not repairable, " + repaired + " file(s) repaired"
                    + (read ? "" : " (the log could not be read)"));

            if (cannot > 0)
            {
                return new StepResult(RepairState.Problem,
                    Words.Count(cannot, "file", "files") + " could not be repaired. Run the DISM steps first, "
                    + "then SFC again. The details are in " + CbsPath + ".");
            }

            if (repaired > 0)
            {
                repairedTotal += repaired;
                continue; // another pass confirms the repair
            }

            if (r.Code != 0 && repairedTotal == 0)
            {
                return new StepResult(RepairState.Failed,
                    "SFC could not finish (exit code " + r.Code + "). The log has what it wrote.");
            }

            return repairedTotal > 0
                ? new StepResult(RepairState.Fixed,
                    "Damaged files were repaired. Pass " + pass + " found nothing more.")
                : new StepResult(RepairState.Passed, "No integrity violations found.");
        }

        return new StepResult(RepairState.Fixed,
            "Damaged files were repaired, and the last pass still repaired some. Run the check again to confirm.");
    }

    // ---------- CHKDSK ----------

    private static async Task<StepResult> ChkdskAsync(RepairContext ctx, CancellationToken ct)
    {
        var drives = DriveInfo.GetDrives()
            .Where(d => d.DriveType == DriveType.Fixed && d.IsReady
                        && d.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (drives.Count == 0) return new StepResult(RepairState.Skipped, "No NTFS disks to scan.");

        var worst = RepairState.Passed;
        var notes = new List<string>();
        var problems = new List<string>();

        foreach (var drive in drives)
        {
            var letter = drive.Name.Substring(0, 2); // "C:"
            ctx.Log("CHKDSK " + letter + " /scan");
            var r = await RunToolAsync(System32("chkdsk.exe"), new[] { letter, "/scan" }, null, null, ct);
            AppendOutput(ctx, "CHKDSK " + letter, r);

            // Exit codes of CHKDSK: 0 no errors, 1 errors found and fixed, 2 cleanup only, 3 errors that were not fixed.
            RepairState state;
            switch (r.Code)
            {
                case 0:
                case 2:
                    state = RepairState.Passed;
                    notes.Add(letter + " no errors");
                    break;
                case 1:
                    state = RepairState.Fixed;
                    notes.Add(letter + " errors found and fixed");
                    break;
                case 3:
                    state = RepairState.Problem;
                    notes.Add(letter + " errors found");
                    problems.Add(letter);
                    break;
                default:
                    state = RepairState.Failed;
                    notes.Add(letter + " could not be scanned (code " + r.Code + ")");
                    break;
            }
            worst = Worse(worst, state);
        }

        var text = string.Join(" · ", notes) + ".";
        if (problems.Count > 0)
            text += " To repair, open a Command Prompt as administrator and run: chkdsk " + problems[0] + " /f";
        return new StepResult(worst, text);
    }

    // ---------- Disk health and free space ----------

    private static async Task<StepResult> DisksAsync(RepairContext ctx, CancellationToken ct)
    {
        var r = await PowerShellAsync(
            "Get-PhysicalDisk | ForEach-Object { 'DISK=' + $_.FriendlyName + '|' + $_.HealthStatus + '|' + $_.OperationalStatus }", ct);
        AppendOutput(ctx, "PowerShell", r);

        var disks = r.Output.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("DISK=", StringComparison.Ordinal))
            .Select(l => l.Substring(5).Split('|'))
            .Where(p => p.Length >= 3)
            .ToList();
        if (disks.Count == 0)
            return new StepResult(RepairState.Failed, "Windows did not list the health of the disks.");

        var state = RepairState.Passed;
        var notes = new List<string>();
        foreach (var disk in disks)
        {
            var name = disk[0].Trim();
            var health = disk[1].Trim();
            if (health.Equals("Healthy", StringComparison.OrdinalIgnoreCase)) continue;

            if (health.Equals("Unhealthy", StringComparison.OrdinalIgnoreCase))
            {
                state = Worse(state, RepairState.Problem);
                notes.Add(name + " is unhealthy: back up your data");
            }
            else
            {
                state = Worse(state, RepairState.Attention);
                notes.Add(name + ": " + health.ToLowerInvariant());
            }
        }

        var free = "";
        try
        {
            var system = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
            var gb = system.AvailableFreeSpace / 1024.0 / 1024.0 / 1024.0;
            free = system.Name.TrimEnd('\\') + " " + gb.ToString("0", CultureInfo.InvariantCulture) + " GB free";
            if (gb < 3)
            {
                state = Worse(state, RepairState.Problem);
                notes.Add("very little free space on " + system.Name.TrimEnd('\\'));
            }
            else if (gb < 10)
            {
                state = Worse(state, RepairState.Attention);
                notes.Add("little free space on " + system.Name.TrimEnd('\\') + ": updates need room");
            }
        }
        catch
        {
            // The free space is a bonus: the health reading above still counts.
        }

        var text = notes.Count == 0
            ? Words.Count(disks.Count, "disk", "disks") + " healthy"
            : string.Join("; ", notes);
        if (free.Length > 0) text += " · " + free;
        return new StepResult(state, text + ".");
    }

    // ---------- Windows Update health ----------

    private static int? ServiceStart(string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name);
        return key?.GetValue("Start") as int?; // 2 automatic, 3 manual, 4 disabled
    }

    private static bool RestartPending()
    {
        var keys = new[]
        {
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending",
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired",
        };
        foreach (var path in keys)
        {
            using var key = Registry.LocalMachine.OpenSubKey(path);
            if (key is not null) return true;
        }
        return false;
    }

    private static async Task<StepResult> UpdateHealthAsync(RepairContext ctx, CancellationToken ct)
    {
        var notes = new List<string>();

        foreach (var (name, label) in new[]
                 {
                     ("wuauserv", "Windows Update"),
                     ("bits", "Background Intelligent Transfer"),
                     ("cryptsvc", "Cryptographic Services"),
                 })
        {
            var start = ServiceStart(name);
            ctx.Log("Service " + name + ": start type " + (start?.ToString(CultureInfo.InvariantCulture) ?? "not found"));
            if (start is null) notes.Add("the " + label + " service was not found");
            else if (start == 4) notes.Add("the " + label + " service is disabled (fine if you did it on purpose)");
        }

        if (RestartPending()) notes.Add("a restart is pending");
        ctx.Log("Restart pending: " + RestartPending());

        var r = await PowerShellAsync(
            "try { $n = (Get-WinEvent -FilterHashtable @{ LogName = 'Microsoft-Windows-WindowsUpdateClient/Operational'; "
            + "Id = 20; StartTime = (Get-Date).AddDays(-30) } -ErrorAction SilentlyContinue | Measure-Object).Count; "
            + "'WUFAIL=' + $n } catch { 'WUFAIL=unknown' }", ct);
        AppendOutput(ctx, "PowerShell", r);

        var m = Regex.Match(r.Output, @"WUFAIL=(\d+)");
        if (m.Success && int.TryParse(m.Groups[1].Value, out var failed) && failed > 0)
            notes.Add(Words.Count(failed, "update install failed", "update installs failed") + " in the last 30 days");

        return notes.Count == 0
            ? new StepResult(RepairState.Passed,
                "The update services are enabled, no restart is pending, and no installs failed in 30 days.")
            : new StepResult(RepairState.Attention, Capitalize(string.Join("; ", notes)) + ".");
    }

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);

    // ---------- Recent system errors ----------

    // Group of event numbers Windows writes for disk trouble. The numbers and provider names do not change with the language.
    private const string EventsScript = """
$s = (Get-Date).AddDays(-7)
function Q($provider, $ids) {
  try {
    Get-WinEvent -FilterHashtable @{ LogName = 'System'; ProviderName = $provider; Id = $ids; StartTime = $s } -ErrorAction Stop |
      Group-Object Id | ForEach-Object { 'EV|' + $provider + '|' + $_.Name + '|' + $_.Count }
  } catch { }
}
Q 'disk' @(7, 11, 51)
Q 'Ntfs' @(55)
Q 'Microsoft-Windows-Kernel-Power' @(41)
""";

    private static async Task<StepResult> EventsAsync(RepairContext ctx, CancellationToken ct)
    {
        var r = await PowerShellAsync(EventsScript, ct);
        AppendOutput(ctx, "PowerShell", r);
        if (r.Code != 0)
            return new StepResult(RepairState.Failed, "Windows did not let the event log be read.");

        var found = r.Output.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("EV|", StringComparison.Ordinal))
            .Select(l => l.Split('|'))
            .Where(p => p.Length == 4 && int.TryParse(p[3], out _))
            .Select(p => (Provider: p[1], Id: p[2], Count: int.Parse(p[3], CultureInfo.InvariantCulture)))
            .ToList();

        if (found.Count == 0)
            return new StepResult(RepairState.Passed, "No serious disk or file system errors in the last 7 days.");

        var serious = false;
        var parts = new List<string>();
        foreach (var (provider, id, count) in found)
        {
            string label;
            switch (provider + "|" + id)
            {
                case "disk|7": label = "bad block on a disk"; serious = true; break;
                case "disk|11": label = "disk controller error"; serious = true; break;
                case "Ntfs|55": label = "damaged file system structure"; serious = true; break;
                case "disk|51": label = "disk error during paging"; break;
                case "Microsoft-Windows-Kernel-Power|41": label = "unexpected shutdown or restart"; break;
                default: label = provider + " " + id; break;
            }
            parts.Add(count + "× " + label);
        }

        var text = "In the last 7 days: " + string.Join(", ", parts) + ".";
        if (serious) text += " This can point to a failing disk or cable: back up your data.";
        return new StepResult(serious ? RepairState.Problem : RepairState.Attention, text);
    }

    // ---------- Reset Windows Update (Expert, on request) ----------

    private static readonly Regex ServiceStateRx = new(
        @"\b(STOPPED|START_PENDING|STOP_PENDING|RUNNING|CONTINUE_PENDING|PAUSE_PENDING|PAUSED)\b", RegexOptions.Compiled);

    private static async Task<string> ServiceStateAsync(string name)
    {
        var r = await RunToolAsync(System32("sc.exe"), new[] { "query", name }, null, null, CancellationToken.None);
        var m = ServiceStateRx.Match(r.Output);
        return m.Success ? m.Groups[1].Value : "";
    }

    // Stops the update services, renames SoftwareDistribution and catroot2 (nothing is deleted),
    // then starts again the services that were running.
    public static async Task<(bool Ok, string Text)> ResetWindowsUpdateAsync()
    {
        var sc = System32("sc.exe");
        var names = new[] { "wuauserv", "bits", "cryptsvc", "msiserver" };
        var lines = new List<string>();
        var wasRunning = new List<string>();
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

        async Task StartAgain()
        {
            foreach (var name in Enumerable.Reverse(names).Where(n => wasRunning.Contains(n)))
                await RunToolAsync(sc, new[] { "start", name }, null, null, CancellationToken.None);
        }

        foreach (var name in names)
        {
            var state = await ServiceStateAsync(name);
            if (state is "RUNNING" or "START_PENDING") wasRunning.Add(name);
            await RunToolAsync(sc, new[] { "stop", name }, null, null, CancellationToken.None);
        }

        var stuck = new List<string>();
        foreach (var name in names)
        {
            var stopped = false;
            for (var i = 0; i < 30 && !stopped; i++)
            {
                var state = await ServiceStateAsync(name);
                stopped = state is "STOPPED" or "";
                if (!stopped) await Task.Delay(1000);
            }
            if (!stopped) stuck.Add(name);
        }

        if (stuck.Count > 0)
        {
            await StartAgain();
            return (false, "Windows would not stop the service " + string.Join(", ", stuck)
                           + ". Nothing was changed. Restart Windows and try again.");
        }

        var ok = true;
        var targets = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SoftwareDistribution"),
            Path.Combine(Environment.SystemDirectory, "catroot2"),
        };
        foreach (var target in targets)
        {
            var label = Path.GetFileName(target);
            if (!Directory.Exists(target))
            {
                lines.Add(label + " was not there, nothing to rename.");
                continue;
            }

            var backup = target + ".bak-" + stamp;
            try
            {
                Directory.Move(target, backup);
                lines.Add(label + " was renamed to " + Path.GetFileName(backup) + ".");
            }
            catch (Exception ex)
            {
                ok = false;
                lines.Add(label + " could not be renamed: " + ex.Message);
            }
        }

        await StartAgain();
        lines.Add("The update services were started again. Windows rebuilds what it needs the next time it checks for updates.");
        return (ok, string.Join("\n", lines));
    }
}
