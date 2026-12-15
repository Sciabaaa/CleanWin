using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CleanUninstaller;

internal sealed record WingetPackage(string Name, string Id, string Version, string Available);

// Talks to winget, Windows' own package manager.
internal static class WingetEngine
{
    // True while apps are being installed or updated: other heavy jobs wait.
    public static volatile bool Busy;

    public const int ProhibitsElevation = unchecked((int)0x8A150056);
    private const int NothingFound = unchecked((int)0x8A150014);
    private const int NoUpdate = unchecked((int)0x8A15002B);

    // Also guards what is written into a command file: an id is only these characters.
    private static readonly Regex ValidId = new(@"^[A-Za-z0-9][A-Za-z0-9_+\-]*(\.[A-Za-z0-9_+\-]+)+$");

    public static bool IsId(string text) => text.Length <= 128 && ValidId.IsMatch(text);

    private static string? _path;

    // The copy inside Program Files is preferred: the app runs as administrator, and the
    // shortcut in the user's folder could be replaced without administrator rights.
    private static async Task<string> FindAsync()
    {
        if (_path is not null) return _path;

        var candidates = new List<string>();
        try
        {
            var powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            var (code, output) = await StartAsync(powershell, new[]
            {
                "-NoProfile", "-NonInteractive", "-Command",
                "(Get-AppxPackage Microsoft.DesktopAppInstaller).InstallLocation",
            }, null, CancellationToken.None);
            var folder = output.Trim();
            if (code == 0 && folder.Length > 0) candidates.Add(Path.Combine(folder, "winget.exe"));
        }
        catch
        {
            // The shortcut below is tried instead.
        }
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            @"Microsoft\WindowsApps\winget.exe"));

        foreach (var candidate in candidates)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var (code, _) = await StartAsync(candidate, new[] { "--version" }, null, timeout.Token);
                if (code == 0) return _path = candidate;
            }
            catch (Exception ex) when (ex is Win32Exception or IOException)
            {
                // Not there, or not allowed: the next one.
            }
        }
        throw new IOException("winget is not available on this PC. Install or update \"App Installer\" "
                              + "from the Microsoft Store, then open this page again.");
    }

    private static async Task<(int Code, string Output)> StartAsync(string file, IEnumerable<string> arguments,
        Action<string>? onLine, CancellationToken ct)
    {
        var start = new ProcessStartInfo
        {
            FileName = file,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new IOException("winget did not start");
        process.StandardInput.Close(); // nothing can wait for an answer nobody sees
        using var killer = ct.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); }
            catch { /* it has already ended */ }
        });

        var output = new StringBuilder();

        async Task Pump(StreamReader reader, bool keep)
        {
            while (await reader.ReadLineAsync() is { } line)
            {
                if (keep) lock (output) output.Append(line).Append('\n');
                var text = line.Trim();
                if (text.Length > 3) onLine?.Invoke(text);
            }
        }

        var reading = Task.WhenAll(Pump(process.StandardOutput, true), Pump(process.StandardError, false));
        await process.WaitForExitAsync();
        // Something an installer left running (an updater, the app itself) can keep the output open
        // for as long as it lives: once winget has ended, the last lines are waited for only briefly.
        if (await Task.WhenAny(reading, Task.Delay(3000)) == reading) await reading;
        else _ = reading.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        lock (output) return (process.ExitCode, output.ToString());
    }

    // ---------- Reading ----------

    private static async Task<List<WingetPackage>> QueryAsync(params string[] arguments)
    {
        var all = arguments.Concat(new[] { "--source", "winget", "--accept-source-agreements", "--disable-interactivity" });
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var (code, output) = await StartAsync(await FindAsync(), all, null, timeout.Token);
        if (timeout.IsCancellationRequested) throw new IOException("winget did not answer. Check the connection.");

        var packages = ParseTable(output);
        if (packages.Count == 0 && code != 0 && code != NothingFound && code != NoUpdate)
            throw new IOException(Explain(code));
        return packages;
    }

    public static Task<List<WingetPackage>> InstalledAsync() => QueryAsync("list");
    public static Task<List<WingetPackage>> UpdatesAsync() => QueryAsync("upgrade");
    public static Task<List<WingetPackage>> SearchAsync(string text) => QueryAsync("search", "--query", text, "--count", "200");

    // winget only prints tables. The headings are translated, so columns are found by their position.
    public static List<WingetPackage> ParseTable(string output)
    {
        var lines = output.Split('\n').Select(l => l.TrimEnd('\r'))
            .Select(l => l.Substring(l.LastIndexOf('\r') + 1)).ToList();
        var found = new List<WingetPackage>();
        var columns = new List<int>();

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Length > 10 && line.All(c => c == '-'))
            {
                columns = i > 0 ? ColumnStarts(lines[i - 1]) : new List<int>();
                continue;
            }
            if (columns.Count < 3) continue;

            var cells = Cells(line, columns);
            if (cells is null || !IsId(cells[1]) || cells[2].Length == 0) continue;

            var available = cells.Count > 3 ? cells[3] : "";
            if (available == "winget") available = "";
            found.Add(new WingetPackage(cells[0], cells[1], cells[2], available));
        }
        return found;
    }

    // Chinese, Japanese and Korean characters take two columns on screen.
    private static int Width(char c) =>
        char.IsLowSurrogate(c) ? 0
        : char.IsHighSurrogate(c) || (c >= 0x1100 && (c <= 0x115F || (c >= 0x2E80 && c <= 0xA4CF)
            || (c >= 0xAC00 && c <= 0xD7A3) || (c >= 0xF900 && c <= 0xFAFF)
            || (c >= 0xFF00 && c <= 0xFF60) || (c >= 0xFFE0 && c <= 0xFFE6))) ? 2
        : 1;

    private static List<int> ColumnStarts(string header)
    {
        var starts = new List<int>();
        var column = 0;
        var afterSpace = true;
        foreach (var c in header)
        {
            if (c != ' ' && afterSpace) starts.Add(column);
            afterSpace = c == ' ';
            column += Width(c);
        }
        return starts;
    }

    // null when the line does not have a space before the id and version columns: it is not a row.
    private static List<string>? Cells(string line, List<int> columns)
    {
        var cells = columns.Select(_ => new StringBuilder()).ToList();
        var column = 0;
        var cell = 0;
        var previous = ' ';
        foreach (var c in line)
        {
            while (cell + 1 < columns.Count && column >= columns[cell + 1])
            {
                cell++;
                if (cell <= 2 && previous != ' ') return null;
            }
            cells[cell].Append(c);
            previous = c;
            column += Width(c);
        }
        return cells.Select(b => b.ToString().Trim()).ToList();
    }

    // ---------- How winget downloads ----------

    public const int HashMismatch = unchecked((int)0x8A150011);

    private static string SettingsFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        @"Packages\Microsoft.DesktopAppInstaller_8wekyb3d8bbwe\LocalState\settings.json");

    // By default winget asks Windows' Delivery Optimization to download. Where that service is
    // limited or switched off it waits a full minute before trying another way. While CleanWin
    // installs, winget is told to download directly; Dispose puts its settings back as they were.
    public static IDisposable DownloadDirectly() => DownloadDirectly(SettingsFile);

    internal static IDisposable DownloadDirectly(string file)
    {
        try
        {
            var folder = Path.GetDirectoryName(file)!;
            if (!Directory.Exists(folder)) return new Restore(() => { });

            var before = File.Exists(file) ? File.ReadAllBytes(file) : null;
            var changed = WithDirectDownload(before is null ? "" : new UTF8Encoding(false).GetString(before));
            if (changed is null) return new Restore(() => { });

            File.WriteAllText(file, changed);
            return new Restore(() =>
            {
                try
                {
                    if (File.ReadAllText(file) != changed) return; // someone else edited it meanwhile
                    if (before is null) File.Delete(file);
                    else File.WriteAllBytes(file, before);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // It stays: the only difference is how winget downloads.
                }
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                       or InvalidOperationException)
        {
            return new Restore(() => { }); // settings that cannot be read are left alone
        }
    }

    // null: nothing to change, because a way of downloading has already been chosen.
    private static string? WithDirectDownload(string json)
    {
        json = json.TrimStart('\uFEFF');
        var root = json.Trim().Length == 0 ? new JsonObject() : JsonNode.Parse(json, null,
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsObject();
        if (root["network"] is null) root["network"] = new JsonObject();
        var network = root["network"]!.AsObject();
        if (network["downloader"] is { } chosen && chosen.ToString() != "default") return null;
        network["downloader"] = "wininet";
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private sealed class Restore : IDisposable
    {
        private Action? _undo;
        public Restore(Action undo) => _undo = undo;
        public void Dispose()
        {
            _undo?.Invoke();
            _undo = null;
        }
    }

    // ---------- Installing ----------

    public static async Task<int> InstallAsync(string id, bool update, Action<string> onLine, CancellationToken ct)
    {
        if (!IsId(id)) throw new ArgumentException("Not a winget id: " + id);
        var (code, _) = await StartAsync(await FindAsync(), Arguments(id, update), onLine, ct);
        return code;
    }

    private static string[] Arguments(string id, bool update) => new[]
    {
        update ? "upgrade" : "install", "--id", id, "--exact", "--source", "winget", "--silent",
        "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity",
    };

    // Some installers refuse to run as administrator. Explorer opens the file with normal rights.
    public static void RunWithoutAdmin(IEnumerable<(string Id, bool Update)> apps)
    {
        var script = new StringBuilder("@echo off\r\n");
        foreach (var (id, update) in apps.Where(a => IsId(a.Id)))
            script.Append("winget ").Append(string.Join(" ", Arguments(id, update))).Append("\r\n");
        script.Append("echo.\r\necho Finished. You can close this window.\r\npause >nul\r\n");

        var file = Path.Combine(Path.GetTempPath(), "cleanwin-get-" + Guid.NewGuid().ToString("N") + ".cmd");
        File.WriteAllText(file, script.ToString(), Encoding.ASCII);
        Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
            "\"" + file + "\"");
    }

    public static bool Succeeded(int code) =>
        code == 0 || code == unchecked((int)0x8A150109) || code == unchecked((int)0x8A15010B);

    public static string Explain(int code) => unchecked((uint)code) switch
    {
        0 => "Done",
        0x8A150109 or 0x8A15010B => "Done, restart the PC to finish",
        0x8A15002B => "No update available",
        0x8A150061 or 0x8A15010D => "Already installed",
        0x8A15010E => "A newer version is already installed",
        0x8A150010 or 0x8A150113 => "No installer for this PC",
        0x8A150011 => "The maker changed the file and winget's list is not updated yet: try again in a few days",
        0x8A150014 => "Not found in winget",
        0x8A150056 => "Cannot be installed as administrator",
        0x8A150101 or 0x8A150103 or 0x8A150111 => "Close the app and try again",
        0x8A150102 => "Another installation is running: try again later",
        0x8A150105 => "The disk is full",
        0x8A150107 => "No internet connection",
        0x8A15010A => "Restart the PC, then try again",
        0x8A15010C => "Cancelled",
        0x8A15010F => "Blocked by a policy of this PC",
        0x8A150114 => "This app cannot be updated: uninstall it, then install it again",
        _ => "winget failed (code 0x" + unchecked((uint)code).ToString("X8") + ")",
    };
}
