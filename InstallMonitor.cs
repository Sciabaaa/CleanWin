using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace CleanUninstaller;

internal enum InstallPhase { Preparing, Downloading, Installing }

// What can be known about one installation. winget sends no progress to other programs, so
// CleanWin measures: the file it downloads, the network, the disk. Only what winget says
// (which address, which version) is read from its messages, in any language.
internal sealed class InstallTracker
{
    private readonly string _id;
    private readonly DateTime _started = DateTime.UtcNow;
    private long _networkAtStart;

    public InstallTracker(string id) => _id = id;

    public InstallPhase Phase { get; private set; }
    public string Url { get; private set; } = "";
    public string Version { get; private set; } = "";
    public long Total { get; set; }         // bytes to download, 0 when the server does not say
    public long Downloaded { get; private set; }
    public TimeSpan Elapsed => DateTime.UtcNow - _started;

    private static readonly Regex Escapes = new(@"\x1B\[[0-9;?]*[A-Za-z]|\x1B\][^\x07\x1B]*(\x07|\x1B\\)");
    // "Downloading https://..." has no colon before the address; "Privacy Url: https://..." has one.
    private static readonly Regex Download = new(@"^[^:：]*?(https?://\S+)$");

    // Returns the address when a download starts with this line.
    public string? Line(string line, long networkNow)
    {
        line = Escapes.Replace(line, "").Trim();
        if (line.Length == 0) return null;

        var match = Download.Match(line);
        if (match.Success)
        {
            Phase = InstallPhase.Downloading;
            Url = match.Groups[1].Value;
            Total = 0;
            Downloaded = 0;
            _networkAtStart = networkNow;
            return Url;
        }

        // Nothing is written while a file is coming in: the next line means it has arrived.
        if (Phase == InstallPhase.Downloading)
        {
            Phase = InstallPhase.Installing;
            if (Total > 0) Downloaded = Total;
        }

        var at = line.IndexOf("[" + _id + "]", StringComparison.OrdinalIgnoreCase);
        if (at >= 0 && Version.Length == 0)
        {
            var after = line.Substring(at + _id.Length + 2).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (after.Length > 0 && after[^1].Any(char.IsDigit)) Version = after[^1];
        }
        return null;
    }

    // fileBytes: what is on disk. Windows may reserve the whole file at once, so it only counts
    // while it is smaller than the total; otherwise the bytes received from the network do.
    public void Sample(long fileBytes, long networkNow)
    {
        if (Phase != InstallPhase.Downloading) return;
        var received = Math.Max(0, networkNow - _networkAtStart);
        long now;
        if (fileBytes > 0 && (Total == 0 || fileBytes < Total)) now = fileBytes;
        else now = Total > 0 ? Math.Min(received, Total - Total / 100) : received;
        Downloaded = Math.Max(Downloaded, now);
    }

    // The size of the files winget is writing for this app.
    public long FileBytes()
    {
        try
        {
            var root = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "WinGet"));
            if (!root.Exists) return 0;
            var since = _started.AddSeconds(-5);
            return root.EnumerateDirectories(_id + ".*")
                .SelectMany(d => d.EnumerateFiles())
                .Where(f => f.LastWriteTimeUtc >= since)
                .Sum(f => f.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static readonly HttpClient Web = new() { Timeout = TimeSpan.FromSeconds(15) };

    // Asks the server how big the installer is: only the headers are read.
    public static async Task<long> SizeAsync(string url)
    {
        foreach (var method in new[] { HttpMethod.Head, HttpMethod.Get })
        {
            try
            {
                using var request = new HttpRequestMessage(method, url);
                request.Headers.UserAgent.ParseAdd("CleanWin");
                using var response = await Web.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
                if (response.IsSuccessStatusCode && response.Content.Headers.ContentLength is > 0 and var size)
                    return size;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException
                                           or InvalidOperationException or UriFormatException)
            {
                // The size stays unknown.
            }
        }
        return 0;
    }

    private static NetworkInterface[] _connections = Array.Empty<NetworkInterface>();
    private static DateTime _listed;

    // Bytes received by this PC since it started, on the connections that reach the internet.
    public static long NetworkBytes()
    {
        try
        {
            // Listing the connections is slow: the list is renewed every few seconds only.
            if (_connections.Length == 0 || DateTime.UtcNow - _listed > TimeSpan.FromSeconds(10))
            {
                _connections = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up
                                && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                                && n.GetIPProperties().GatewayAddresses.Count > 0)
                    .ToArray();
                _listed = DateTime.UtcNow;
            }
            return _connections.Sum(n => n.GetIPStatistics().BytesReceived);
        }
        catch (NetworkInformationException)
        {
            _connections = Array.Empty<NetworkInterface>();
            return 0;
        }
    }

    // A line of winget without the codes meant for a terminal.
    public static string Clean(string line) => Escapes.Replace(line, "").Trim();

    public static string Size(double bytes) =>
        bytes >= 1024d * 1024 * 1024 ? (bytes / (1024d * 1024 * 1024)).ToString("0.00") + " GB"
        : bytes >= 1024d * 1024 ? (bytes / (1024d * 1024)).ToString("0.0") + " MB"
        : (bytes / 1024d).ToString("0") + " KB";

    // As on a stopwatch: 02:05, or 1:02:05.
    public static string Clock(TimeSpan t) =>
        (t.TotalHours >= 1 ? (int)t.TotalHours + ":" : "") + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00");

    public static string Time(TimeSpan t) =>
        t.TotalHours >= 1 ? (int)t.TotalHours + " h " + t.Minutes + " min"
        : t.TotalMinutes >= 1 ? (int)t.TotalMinutes + " min " + t.Seconds + " s"
        : t.Seconds + " s";
}

// One program that is taking part in the installation, as shown on the screen.
public sealed record ProcessRow(string Name, string Cpu, string Memory, string Disk);

// Which programs are installing and whether they are doing anything. Installers say nothing,
// so this is how a slow one is told apart from one that is waiting.
internal sealed class InstallerWatch
{
    private sealed record Seen(string Name, DateTime Since, double Cpu, ulong Bytes);

    private Dictionary<int, Seen> _seen = new();
    private DateTime _lastActive = DateTime.UtcNow, _lastSample = DateTime.UtcNow;

    public List<ProcessRow> Rows { get; private set; } = new();
    public TimeSpan Quiet => DateTime.UtcNow - _lastActive;

    public void Reset()
    {
        _seen = new();
        Rows = new();
        _lastActive = _lastSample = DateTime.UtcNow;
    }

    // Waiting for a download is not a quiet installer.
    public void Wake() => _lastActive = DateTime.UtcNow;

    // Returns what happened since the last call: programs that started or ended.
    public List<string> Sample()
    {
        var events = new List<string>();
        var seconds = Math.Max(0.2, (DateTime.UtcNow - _lastSample).TotalSeconds);
        _lastSample = DateTime.UtcNow;

        var seen = new Dictionary<int, Seen>();
        var rows = new List<ProcessRow>();
        var active = false;
        foreach (var (id, name) in ProcessTree.StartedBy(Environment.ProcessId))
        {
            if (name.Equals("conhost.exe", StringComparison.OrdinalIgnoreCase)) continue;
            var known = _seen.TryGetValue(id, out var was) && was.Name == name;
            double cpu = known ? was!.Cpu : 0;
            ulong bytes = known ? was!.Bytes : 0;
            long memory = 0;
            var file = "";
            try
            {
                using var process = Process.GetProcessById(id);
                memory = process.WorkingSet64;
                cpu = process.TotalProcessorTime.TotalMilliseconds;
                if (GetProcessIoCounters(process.Handle, out var io)) bytes = io.Read + io.Write;
                if (!known) file = process.MainModule?.FileName ?? "";
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException
                                           or System.ComponentModel.Win32Exception)
            {
                // It has just ended, or does not let itself be read.
            }

            var cpuDelta = known ? Math.Max(0, cpu - was!.Cpu) : 0;
            var byteDelta = known && bytes > was!.Bytes ? bytes - was.Bytes : 0;
            // winget only waits for the installer: it does not count as work.
            if (!name.Equals("winget.exe", StringComparison.OrdinalIgnoreCase))
                active |= !known || cpuDelta > 30 || byteDelta > 64 * 1024;

            if (!known) events.Add("Started " + name + (file.Length > 0 ? "  ·  " + file : ""));
            seen[id] = new Seen(name, known ? was!.Since : DateTime.UtcNow, cpu, bytes);
            rows.Add(new ProcessRow(name,
                (cpuDelta / (seconds * 10 * Environment.ProcessorCount)).ToString("0") + "%",
                memory > 0 ? InstallTracker.Size(memory) : "—",
                InstallTracker.Size(byteDelta / seconds) + "/s"));
        }

        foreach (var (id, gone) in _seen)
            if (!seen.ContainsKey(id))
                events.Add("Ended " + gone.Name + " after " + InstallTracker.Clock(DateTime.UtcNow - gone.Since));

        _seen = seen;
        Rows = rows;
        if (active) _lastActive = DateTime.UtcNow;
        return events;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperations, WriteOperations, OtherOperations, Read, Write, Other;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetProcessIoCounters(IntPtr process, out IoCounters counters);
}

// The files that appear and disappear in the folders where apps live, while installing.
// Windows does not say who wrote them: it can also be another program.
internal sealed class FileWatch : IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly object _lock = new();
    private readonly List<string> _waiting = new();
    private readonly HashSet<string> _listed = new(StringComparer.OrdinalIgnoreCase);
    private int _more;

    public int Written { get; private set; }
    public int Removed { get; private set; }

    // Folders that Windows fills all the time on its own.
    private static readonly string[] Noise =
    {
        @"\Microsoft\Windows Defender", @"\Microsoft\Search\", @"\Microsoft\Diagnosis",
        @"\USOShared", @"\USOPrivate", @"\Microsoft\Network\",
    };

    public FileWatch(IEnumerable<string> folders)
    {
        foreach (var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (folder.Length == 0 || !Directory.Exists(folder)) continue;
            try
            {
                var watcher = new FileSystemWatcher(folder)
                {
                    IncludeSubdirectories = true,
                    InternalBufferSize = 64 * 1024,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                };
                watcher.Created += (_, e) => Note("+", e.FullPath);
                watcher.Deleted += (_, e) => Note("−", e.FullPath);
                watcher.Renamed += (_, e) => Note("+", e.FullPath);
                watcher.EnableRaisingEvents = true;
                _watchers.Add(watcher);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // This folder is not watched.
            }
        }
    }

    private void Note(string sign, string path)
    {
        if (Noise.Any(n => path.Contains(n, StringComparison.OrdinalIgnoreCase))) return;
        lock (_lock)
        {
            if (sign == "+") Written++; else Removed++;
            if (!_listed.Add(sign + path)) return;
            if (_listed.Count > 20000) _listed.Clear();
            if (_waiting.Count < 6) _waiting.Add(sign + "  " + path);
            else _more++;
        }
    }

    // A few names at a time, and how many others there were.
    public (List<string> Lines, int More) Take()
    {
        lock (_lock)
        {
            var result = (_waiting.ToList(), _more);
            _waiting.Clear();
            _more = 0;
            return result;
        }
    }

    public void ResetCount()
    {
        lock (_lock) Written = Removed = 0;
    }

    public void Dispose()
    {
        foreach (var watcher in _watchers) watcher.Dispose();
        _watchers.Clear();
    }
}

// How fast the disks are being written, from Windows' own performance counters.
internal sealed class DiskMeter : IDisposable
{
    private IntPtr _query, _counter;

    public DiskMeter()
    {
        if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0) { _query = IntPtr.Zero; return; }
        // The English name works whatever the language of Windows.
        if (PdhAddEnglishCounter(_query, @"\PhysicalDisk(_Total)\Disk Write Bytes/sec", IntPtr.Zero, out _counter) != 0)
            Dispose();
        else
            PdhCollectQueryData(_query); // a rate needs two readings
    }

    // Bytes per second since the last call, or -1 when Windows does not say.
    public double Read()
    {
        if (_query == IntPtr.Zero || PdhCollectQueryData(_query) != 0) return -1;
        return PdhGetFormattedCounterValue(_counter, 0x200 /* double */, IntPtr.Zero, out var value) == 0
               && value.Status <= 1 ? value.Value : -1;
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero) PdhCloseQuery(_query);
        _query = IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CounterValue
    {
        public uint Status;
        public double Value;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhOpenQueryW")]
    private static extern int PdhOpenQuery(string? source, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")]
    private static extern int PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern int PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll")]
    private static extern int PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out CounterValue value);

    [DllImport("pdh.dll")]
    private static extern int PdhCloseQuery(IntPtr query);
}
