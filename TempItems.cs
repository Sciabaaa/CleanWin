using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace CleanUninstaller;

// One kind of temporary files, shown as a line of the "Temp files" page.
public sealed class TempCategory : INotifyPropertyChanged
{
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public int Risk { get; init; } = 1;                 // 1 = Safe, 2 = Check
    public bool IsRecycleBin { get; init; }
    internal List<TempSpec> Specs { get; init; } = new();

    private bool _selected;
    public bool Selected { get => _selected; set { _selected = value; Changed(); } }

    private long _size;
    public long Size { get => _size; set { _size = value; Changed(); } }

    private bool _scanned;
    public bool Scanned { get => _scanned; set { _scanned = value; Changed(); } }

    public string SizeText => !Scanned ? "..." : Size == 0 ? "Empty" : TempCleaner.Format(Size);
    public string RiskColor => Risk == 1 ? Palette.Green : Palette.Yellow;
    public string RiskTip => Risk == 1 ? "1 · Safe" : "2 · Check: Windows or your apps will rebuild it, so the next start can be a bit slower";

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}

// A folder whose CONTENTS are temporary (the folder itself is never removed), optionally only some files.
internal sealed record TempSpec(string Dir, string[]? Patterns = null);

internal static class TempCleaner
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RecycleInfo
    {
        public int Size;
        public long Bytes;
        public long Items;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBinW(string? root, ref RecycleInfo info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBinW(IntPtr window, string? root, uint flags);

    public static string Format(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return (unit == 0 ? value.ToString("0") : value.ToString("0.#")) + " " + units[unit];
    }

    private static string Special(Environment.SpecialFolder f) => Environment.GetFolderPath(f);

    public static List<TempCategory> Categories()
    {
        var local = Special(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Special(Environment.SpecialFolder.ApplicationData);
        var windows = Special(Environment.SpecialFolder.Windows);
        var programData = Special(Environment.SpecialFolder.CommonApplicationData);
        string P(string a, params string[] rest) => a.Length == 0 ? "" : Path.Combine(rest.Prepend(a).ToArray());

        TempCategory Make(string name, string description, int risk, params TempSpec[] specs) => new()
        {
            Name = name, Description = description, Risk = risk,
            Specs = specs.Where(s => s.Dir.Length > 0).ToList(), Selected = true,
        };

        var list = new List<TempCategory>
        {
            Make("Your temporary files", "The Temp folder of your account: leftovers of installers and apps.", 1,
                new TempSpec(Path.GetTempPath())),
            Make("Windows temporary files", "The Temp folder of Windows and of all users.", 1,
                new TempSpec(P(windows, "Temp"))),
            Make("Internet temporary files", "Old copies of web pages kept by Windows and Internet Explorer.", 1,
                new TempSpec(P(local, "Microsoft", "Windows", "INetCache")),
                new TempSpec(P(local, "Microsoft", "Windows", "WebCache"))),
            Make("Crash dumps and error reports", "Memory dumps and reports made after an app or Windows crashed.", 1,
                new TempSpec(P(local, "CrashDumps")),
                new TempSpec(P(windows, "Minidump")),
                new TempSpec(windows, new[] { "MEMORY.DMP" }),
                new TempSpec(P(local, "Microsoft", "Windows", "WER")),
                new TempSpec(P(programData, "Microsoft", "Windows", "WER"))),
            Make("Windows logs", "Installation and servicing logs (CBS, DISM, setup).", 1,
                new TempSpec(P(windows, "Logs", "CBS"), new[] { "*.log", "*.cab" }),
                new TempSpec(P(windows, "Logs", "DISM"), new[] { "*.log" }),
                new TempSpec(P(windows, "Panther"), new[] { "*.log", "*.xml" })),
            Make("Thumbnail and icon caches", "Small pictures Explorer keeps to show files quickly.", 1,
                new TempSpec(P(local, "Microsoft", "Windows", "Explorer"),
                    new[] { "thumbcache_*.db", "iconcache_*.db" })),
            Make("Browser caches", "Cached pages and files of Chrome, Edge, Brave, Opera and Firefox. "
                                   + "Passwords, history and cookies are NOT touched.", 1,
                BrowserSpecs(local, roaming)),
            Make("App caches", "Cache of Discord, Steam's browser, Spotify, Teams and Slack.", 1,
                new TempSpec(P(roaming, "discord", "Cache")), new TempSpec(P(roaming, "discord", "Code Cache")),
                new TempSpec(P(roaming, "discord", "GPUCache")),
                new TempSpec(P(local, "Steam", "htmlcache")),
                new TempSpec(P(local, "Spotify", "Data")), // not "Storage": the offline songs are there
                new TempSpec(P(roaming, "Microsoft", "Teams", "Cache")),
                new TempSpec(P(roaming, "Slack", "Cache")), new TempSpec(P(roaming, "Slack", "Code Cache"))),
            Make("Windows Update downloads", "Update files already installed. Windows downloads again what it needs.", 2,
                new TempSpec(P(windows, "SoftwareDistribution", "Download")),
                new TempSpec(P(windows, "SoftwareDistribution", "DeliveryOptimization")),
                new TempSpec(P(windows, "ServiceProfiles", "NetworkService", "AppData", "Local", "Microsoft",
                    "Windows", "DeliveryOptimization", "Cache"))),
            Make("Graphics shader caches", "DirectX, NVIDIA and AMD caches. Games rebuild them: the first start is slower.", 2,
                new TempSpec(P(local, "D3DSCache")), new TempSpec(P(local, "NVIDIA", "DXCache")),
                new TempSpec(P(local, "NVIDIA", "GLCache")), new TempSpec(P(local, "AMD", "DxCache")),
                new TempSpec(P(local, "AMD", "GLCache")), new TempSpec(P(local, "NVIDIA Corporation", "NV_Cache"))),
            Make("Prefetch", "Windows' list of apps you start often. Rebuilt on its own.", 2,
                new TempSpec(P(windows, "Prefetch"), new[] { "*.pf" })),
        };

        var recycle = new TempCategory
        {
            Name = "Recycle Bin", Description = "Files you deleted. They cannot be restored after this.", Risk = 2,
            IsRecycleBin = true, Selected = false,
        };
        list.Add(recycle);
        return list;
    }

    private static TempSpec[] BrowserSpecs(string local, string roaming)
    {
        var specs = new List<TempSpec>();
        var roots = new[]
        {
            Path.Combine(local, "Google", "Chrome", "User Data"),
            Path.Combine(local, "Microsoft", "Edge", "User Data"),
            Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data"),
            Path.Combine(local, "Vivaldi", "User Data"),
            Path.Combine(roaming, "Opera Software", "Opera Stable"),
        };
        foreach (var root in roots)
        {
            try
            {
                if (!Directory.Exists(root)) continue;
                var profiles = Directory.EnumerateDirectories(root)
                    .Where(d => { var n = Path.GetFileName(d); return n == "Default" || n.StartsWith("Profile ", StringComparison.Ordinal); })
                    .ToList();
                profiles.Add(root); // Opera keeps its cache next to its data
                foreach (var profile in profiles)
                    foreach (var cache in new[] { "Cache", "Code Cache", "GPUCache", "DawnCache", "GrShaderCache" })
                        specs.Add(new TempSpec(Path.Combine(profile, cache)));
            }
            catch
            {
                // a browser that cannot be read is skipped
            }
        }

        // Firefox: one cache folder per profile, under Local.
        try
        {
            var firefox = Path.Combine(local, "Mozilla", "Firefox", "Profiles");
            if (Directory.Exists(firefox))
                foreach (var profile in Directory.EnumerateDirectories(firefox))
                {
                    specs.Add(new TempSpec(Path.Combine(profile, "cache2")));
                    specs.Add(new TempSpec(Path.Combine(profile, "startupCache")));
                }
        }
        catch
        {
            // skipped
        }
        return specs.ToArray();
    }

    // ---------- Reading (nothing is changed) ----------

    private static readonly EnumerationOptions Walk = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint, // links are never followed
    };

    public static void Measure(TempCategory category)
    {
        long size = 0;
        try
        {
            if (category.IsRecycleBin)
            {
                var info = new RecycleInfo { Size = Marshal.SizeOf<RecycleInfo>() };
                if (SHQueryRecycleBinW(null, ref info) == 0) size = info.Bytes;
            }
            else
            {
                foreach (var spec in category.Specs)
                    foreach (var file in FilesOf(spec))
                    {
                        try { size += new FileInfo(file).Length; } catch { }
                    }
            }
        }
        catch
        {
            // what cannot be read counts as zero
        }
        category.Size = size;
        category.Scanned = true;
    }

    // .NET unpacks some of CleanWin's own files in the Temp folder and needs them while it runs.
    private static readonly string OwnFiles = Path.Combine(Path.GetTempPath(), ".net", "CleanWin");

    private static bool IsOwn(string path) =>
        path.Equals(OwnFiles, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(OwnFiles + @"\", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> FilesOf(TempSpec spec)
    {
        if (!Directory.Exists(spec.Dir)) yield break;
        var patterns = spec.Patterns ?? new[] { "*" };
        var recurse = spec.Patterns is null;
        foreach (var pattern in patterns)
        {
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(spec.Dir, pattern,
                    recurse ? Walk : new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint });
            }
            catch
            {
                continue;
            }
            foreach (var file in files)
                if (!IsOwn(file)) yield return file;
        }
    }

    // ---------- Cleaning (permanent: these files are temporary by nature) ----------

    // Returns the bytes freed; skipped counts the items that are in use or protected.
    public static long Clean(TempCategory category, out int skipped)
    {
        skipped = 0;
        long freed = 0;
        var left = 0;

        if (category.IsRecycleBin)
        {
            try
            {
                var before = category.Size;
                // 1 = no confirmation, 2 = no progress window, 4 = no sound
                if (SHEmptyRecycleBinW(IntPtr.Zero, null, 7) == 0) freed = before;
                else left++;
            }
            catch
            {
                left++;
            }
            skipped = left;
            return freed;
        }

        foreach (var spec in category.Specs)
        {
            if (!Directory.Exists(spec.Dir) || (spec.Patterns is null && !IsAllowed(spec.Dir))) continue;
            if (spec.Patterns is null)
            {
                freed += EmptyFolder(spec.Dir, ref left);
            }
            else
            {
                foreach (var file in FilesOf(spec).ToList())
                {
                    try
                    {
                        var length = new FileInfo(file).Length;
                        File.SetAttributes(file, FileAttributes.Normal);
                        File.Delete(file);
                        freed += length;
                    }
                    catch
                    {
                        left++;
                    }
                }
            }
        }
        skipped = left;
        return freed;
    }

    // Never a disk, a user folder or Windows itself: only the known temporary places.
    private static bool IsAllowed(string dir)
    {
        var full = Path.GetFullPath(dir).TrimEnd('\\');
        if (full.Length < 10) return false;
        var name = Path.GetFileName(full);
        return !(name.Equals("Windows", StringComparison.OrdinalIgnoreCase)
                 || name.Equals("Users", StringComparison.OrdinalIgnoreCase)
                 || name.Equals("AppData", StringComparison.OrdinalIgnoreCase)
                 || name.Equals("Local", StringComparison.OrdinalIgnoreCase)
                 || name.Equals("Roaming", StringComparison.OrdinalIgnoreCase)
                 || name.Equals("ProgramData", StringComparison.OrdinalIgnoreCase));
    }

    // Removes everything inside the folder and keeps the folder. Files in use are left.
    private static long EmptyFolder(string folder, ref int left)
    {
        long freed = 0;
        IEnumerable<string> entries;
        try { entries = Directory.EnumerateFileSystemEntries(folder).ToList(); }
        catch { left++; return 0; }

        foreach (var entry in entries)
        {
            if (IsOwn(entry)) continue;
            try
            {
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    // A link: remove only the link, never what it points to.
                    if ((attributes & FileAttributes.Directory) != 0) Directory.Delete(entry, false);
                    else File.Delete(entry);
                }
                else if ((attributes & FileAttributes.Directory) != 0)
                {
                    freed += EmptyFolder(entry, ref left);
                    try { Directory.Delete(entry, false); } catch { left++; }
                }
                else
                {
                    var length = new FileInfo(entry).Length;
                    File.SetAttributes(entry, FileAttributes.Normal);
                    File.Delete(entry);
                    freed += length;
                }
            }
            catch
            {
                left++;
            }
        }
        return freed;
    }
}
