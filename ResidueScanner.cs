using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CleanUninstaller;

public enum ResidueKind { Folder, File, RegistryKey, StartupEntry, Service, ScheduledTask, FirewallRule, PathEntry }

public sealed class Residue
{
    public ResidueKind Kind { get; init; }
    public string Location { get; init; } = "";
    public string Reason { get; init; } = "";

    // 1 = Safe (green), 2 = Check (orange), 3 = Careful (red).
    public int Risk { get; init; } = 2;

    // True when the item may hold the user's own settings or data (Safe Vault or permanent deletion).
    public bool PersonalData { get; init; }

    // A folder that other installed programs use too: never removed.
    public bool SharedFolder { get; init; }

    // For a PATH entry: the program folder whose entries are cut out.
    public string Target { get; init; } = "";

    public Residue WithTarget(string target) => new()
    {
        Kind = Kind,
        Location = Location,
        Reason = Reason,
        Risk = Risk,
        PersonalData = PersonalData,
        SharedFolder = SharedFolder,
        Target = target,
    };

    public Residue AtLeast(int risk) => Risk >= risk ? this : new Residue
    {
        Kind = Kind,
        Location = Location,
        Reason = Reason,
        Risk = risk,
        PersonalData = PersonalData,
        SharedFolder = SharedFolder,
        Target = Target,
    };

    public string KindText => Kind switch
    {
        ResidueKind.Folder => "Folder",
        ResidueKind.File => "File",
        ResidueKind.RegistryKey => "Registry key",
        ResidueKind.StartupEntry => "Startup entry",
        ResidueKind.Service => "Service",
        ResidueKind.ScheduledTask => "Scheduled task",
        ResidueKind.FirewallRule => "Firewall rule",
        ResidueKind.PathEntry => "PATH entry",
        _ => "Other",
    };

    public string RiskLabel => Risk switch { 1 => "Safe", 2 => "Check", _ => "Careful" };
    public string RiskText => Risk + " · " + RiskLabel;
    public string RiskColor => Risk switch { 1 => Palette.Green, 2 => Palette.Yellow, _ => Palette.Red };
    public string RiskBackground => Risk switch { 1 => Palette.GreenSoft, 2 => Palette.OrangeSoft, _ => Palette.RedSoft };
    public string Summary => KindText + " · " + Reason;
}

// READ-ONLY. Looks for leftovers and explains why each one was found. Never deletes or changes anything.
//
// Risk 1 (Safe):    certainly belongs to the program (it points into the program's own install folder).
// Risk 2 (Check):   only the name looks similar. A similar name alone is never proof.
// Risk 3 (Careful): may hold the user's own settings or data (AppData, ProgramData).
public static partial class ResidueScanner
{
    private static readonly Regex VersionToken = new(@"^[vV]?\d+(\.\d+)+\S*$", RegexOptions.Compiled);

    private static readonly HashSet<string> NoiseTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "x64", "x86", "64-bit", "32-bit", "64bit", "32bit", "amd64", "win64", "win32",
    };

    private static readonly HashSet<string> NeverMatchNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "microsoft", "windows", "classes", "policies", "wow6432node", "google", "mozilla", "adobe",
    };

    private sealed class Collector
    {
        private readonly Dictionary<string, Residue> _found = new(StringComparer.OrdinalIgnoreCase);

        public void Add(ResidueKind kind, string location, string reason, int risk, bool personal = false,
                        bool shared = false)
        {
            // Never offer system, driver or hardware locations, whatever the reason they were found.
            // (The system PATH is the one exception: only the program's own entry is cut out of it.)
            if (kind != ResidueKind.PathEntry
                && ProtectionPolicy.IsProtectedLocation(location) && !IsDisposable(location)) return;

            // Same location found twice: keep the strongest evidence (lowest risk number).
            lock (_found) // two searches run at the same time
            {
                if (_found.TryGetValue(location, out var existing) && existing.Risk <= risk) return;

                _found[location] = new Residue
                {
                    Kind = kind,
                    Location = location,
                    Reason = reason,
                    Risk = risk,
                    PersonalData = personal,
                    SharedFolder = shared,
                };
            }
        }

        // The only places inside the Windows folder that hold disposable traces.
        private static bool IsDisposable(string location)
        {
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            return location.StartsWith(windows + @"\Temp\", StringComparison.OrdinalIgnoreCase)
                   || location.StartsWith(windows + @"\Prefetch\", StringComparison.OrdinalIgnoreCase);
        }

        public List<Residue> ToSortedList() =>
            _found.Values
                .OrderBy(r => r.Risk)
                .ThenBy(r => r.Location, StringComparer.OrdinalIgnoreCase)
                .ToList();
    }

    public static List<Residue> Scan(InstalledProgram p, IReadOnlyList<InstalledProgram> installed,
                                     TraceProfile traces)
    {
        var c = new Collector();
        var folder = ProgramFolders.Resolve(p, installed);
        var root = folder.Root;
        var publisherKey = Normalize(p.Publisher);

        // 1. Still registered in the Uninstall list.
        if (UninstallRunner.EntryExists(p))
        {
            c.Add(ResidueKind.RegistryKey,
                p.RegistryPath,
                p.IsBroken ? "Entry of this app in the list of installed apps"
                           : "Leftover entry in the list of installed apps", 1);
        }

        // 2. The install folder itself.
        if (root.Length > 0 && Directory.Exists(root))
        {
            var count = CountFiles(root, 5000);
            var text = count >= 5000 ? "5000+ files" : Words.Count(count, "file", "files");
            if (folder.IsExclusive)
                c.Add(ResidueKind.Folder, root, "Install folder of the app still exists (" + text + ")", 1,
                    personal: HoldsPersonalFiles(root));
            else
                c.Add(ResidueKind.Folder, root,
                    "Install folder that other installed apps also use (" + text + ")", 3, personal: true,
                    shared: true);
        }

        // 3. Folders and registry keys with the program's name (weak evidence).
        var keys = NameKeys(p, folder, installed);
        var otherFolders = ProgramFolders.OtherFolders(p, installed);
        if (keys.Count > 0)
        {
            ScanNamedLocations(keys, publisherKey, otherFolders, c);
            foreach (var key in keys) ScanRegistryByName(key, publisherKey, c);
        }
        ScanLooseNames(LooseKeys(p, traces, installed, publisherKey), keys, publisherKey, otherFolders, c);

        // 4. Entries that point into the install folder (strong evidence).
        // Pointers into folders of other programs belong to them, not to this one.
        bool Own(string? data) =>
            root.Length > 0 && !folder.Shared
            && PointsInto(data, root) && !folder.OtherRoots.Any(o => PointsInto(data, o));

        if (root.Length > 0 && !folder.Shared)
        {
            ScanStartup(Own, c);
            ScanAppPaths(Own, c);
            ScanServices(Own, c);
        }

        // 5. Everywhere else: whole registry, temporary files, shortcuts, Steam's own folders.
        var steamId = SteamLibraries.AppId(p.KeyName, p.UninstallCommand);
        // The registry search is the slowest: the others run while it works.
        var registry = System.Threading.Tasks.Task.Run(() => ScanWholeRegistry(Own, traces, p.KeyName, c));
        ScanTemporary(keys, traces, c);
        ScanShortcuts(keys, Own, steamId, c);
        ScanSteam(steamId, p.InstallLocation, c);
        registry.GetAwaiter().GetResult();

        var found = c.ToSortedList()
            .Select(r => r.Kind == ResidueKind.PathEntry ? r.WithTarget(root) : r)
            .ToList();

        // The values inside the program's own entry go away with the entry: never listed one by one.
        found = found.Where(r =>
                !r.Location.StartsWith(p.RegistryPath + "   [value: ", StringComparison.OrdinalIgnoreCase)
                && !r.Location.StartsWith(p.RegistryPath + @"\", StringComparison.OrdinalIgnoreCase))
            .ToList();

        // A broken program that does not say where it is installed: its folder is only a guess,
        // so nothing found through it is "Safe".
        if (p.IsBroken && ProgramFolders.CleanPath(p.InstallLocation).Length == 0)
            found = found.Select(r => r.Location == p.RegistryPath ? r : r.AtLeast(2)).ToList();

        // Drivers and runtimes are shared: nothing of theirs is ever marked "Safe".
        return p.IsProtected ? found.Select(r => r.AtLeast(2)).ToList() : found;
    }

    // ---------- Install folder ----------

    // Saves, profiles or projects inside the install folder: the person must decide.
    private static bool HoldsPersonalFiles(string root)
    {
        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                MaxRecursionDepth = 4,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
            };
            return Directory.EnumerateFileSystemEntries(root, "*", options).Take(20000).Any(entry =>
                Regex.IsMatch(Path.GetFileName(entry),
                    @"^(saves?|savegames?|saved|profiles?|projects?|screenshots|worlds|userdata)$|\.(sav|save)$",
                    RegexOptions.IgnoreCase));
        }
        catch
        {
            return true; // if unsure, treat it as personal
        }
    }

    private static int CountFiles(string dir, int cap)
    {
        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
            };
            var n = 0;
            foreach (var f in Directory.EnumerateFiles(dir, "*", options))
            {
                n++;
                if (n >= cap) break;
            }
            return n;
        }
        catch
        {
            return 0;
        }
    }

    // ---------- Name matching (weak evidence) ----------

    // "Notepad++ (64-bit x64)" -> "notepad"; "7-Zip 24.08 (x64)" -> "7zip".
    internal static string Normalize(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";

        var sb = new StringBuilder();
        var depth = 0;
        foreach (var ch in s)
        {
            if (ch == '(' || ch == '[') { depth++; continue; }
            if (ch == ')' || ch == ']') { if (depth > 0) depth--; continue; }
            if (depth == 0) sb.Append(ch);
        }

        var result = new StringBuilder();
        foreach (var token in sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (NoiseTokens.Contains(token) || VersionToken.IsMatch(token)) continue;
            foreach (var ch in token)
            {
                if (char.IsLetterOrDigit(ch)) result.Append(char.ToLowerInvariant(ch));
            }
        }
        return result.ToString();
    }

    private static string Folder(Environment.SpecialFolder f)
    {
        try { return Environment.GetFolderPath(f); }
        catch { return ""; }
    }

    private static List<string> SafeDirectories(string dir)
    {
        try { return Directory.EnumerateDirectories(dir).ToList(); }
        catch { return new List<string>(); }
    }

    private static string HiveName(RegistryHive hive) => hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM";

    private static void ScanRegistryByName(string nameKey, string publisherKey, Collector c)
    {
        var bases = new (RegistryHive Hive, string SubPath)[]
        {
            (RegistryHive.CurrentUser, "Software"),
            (RegistryHive.LocalMachine, "SOFTWARE"),
            (RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node"),
        };

        foreach (var (hive, subPath) in bases)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(subPath);
                if (key is null) continue;

                foreach (var name in key.GetSubKeyNames())
                {
                    if (NeverMatchNames.Contains(name)) continue;

                    var n = Normalize(name);
                    var location = HiveName(hive) + @"\" + subPath + @"\" + name;

                    if (n == nameKey)
                    {
                        c.Add(ResidueKind.RegistryKey, location,
                            "Registry key named like the app (name match only, not proof)", 2);
                    }
                    else if (publisherKey.Length >= 3 && n == publisherKey)
                    {
                        try
                        {
                            using var publisherSubKey = key.OpenSubKey(name);
                            if (publisherSubKey is null) continue;

                            foreach (var child in publisherSubKey.GetSubKeyNames())
                            {
                                if (Normalize(child) != nameKey) continue;
                                c.Add(ResidueKind.RegistryKey, location + @"\" + child,
                                    "Registry key under the publisher's key, named like the app (name match only)", 2);
                            }
                        }
                        catch
                        {
                            // Unreadable publisher key: skip it.
                        }
                    }
                }
            }
            catch
            {
                // Unreadable registry location: skip it.
            }
        }
    }

    // ---------- Pointers into the install folder (strong evidence) ----------

    // True if the text contains the folder path as a real path (not just the start of a longer folder name).
    private static bool PointsInto(string? data, string root)
    {
        if (string.IsNullOrEmpty(data) || root.Length == 0) return false;

        var start = 0;
        while (true)
        {
            var i = data.IndexOf(root, start, StringComparison.OrdinalIgnoreCase);
            if (i < 0) return false;

            var end = i + root.Length;
            if (end >= data.Length) return true;

            var ch = data[end];
            if (ch is '\\' or '"' or ',' or ';' or '\'' or '|') return true;

            start = i + 1;
        }
    }

    private static void ScanStartup(Func<string?, bool> own, Collector c)
    {
        var runKeys = new (RegistryHive Hive, string SubPath)[]
        {
            (RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run"),
            (RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run"),
            (RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run"),
        };

        foreach (var (hive, subPath) in runKeys)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(subPath);
                if (key is null) continue;

                foreach (var valueName in key.GetValueNames())
                {
                    if (key.GetValue(valueName) is string data && own(data))
                    {
                        c.Add(ResidueKind.StartupEntry,
                            HiveName(hive) + @"\" + subPath + "   [value: " + valueName + "]",
                            "Startup entry that starts a file from the install folder", 1);
                    }
                }
            }
            catch
            {
                // Skip.
            }
        }
    }

    private static void ScanAppPaths(Func<string?, bool> own, Collector c)
    {
        var appPaths = new (RegistryHive Hive, string SubPath)[]
        {
            (RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\App Paths"),
            (RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths"),
            (RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths"),
        };

        foreach (var (hive, subPath) in appPaths)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(subPath);
                if (key is null) continue;

                foreach (var name in key.GetSubKeyNames())
                {
                    try
                    {
                        using var sub = key.OpenSubKey(name);
                        if (sub is null) continue;

                        var defaultValue = sub.GetValue("") as string;
                        var pathValue = sub.GetValue("Path") as string;

                        if (own(defaultValue) || own(pathValue))
                        {
                            c.Add(ResidueKind.RegistryKey,
                                HiveName(hive) + @"\" + subPath + @"\" + name,
                                "App Paths entry that points into the install folder", 1);
                        }
                    }
                    catch
                    {
                        // Skip this entry.
                    }
                }
            }
            catch
            {
                // Skip.
            }
        }
    }

    private static void ScanServices(Func<string?, bool> own, Collector c)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var services = baseKey.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            if (services is null) return;

            foreach (var name in services.GetSubKeyNames())
            {
                try
                {
                    using var sub = services.OpenSubKey(name);
                    if (sub is null) continue;

                    // Kernel, file system and adapter drivers (types 1, 2, 4, 8) are never offered.
                    var type = sub.GetValue("Type") is int t ? t : 0x10;
                    if ((type & 0xF) != 0) continue;

                    if (sub.GetValue("ImagePath") is string image && own(image))
                    {
                        c.Add(ResidueKind.Service,
                            @"HKLM\SYSTEM\CurrentControlSet\Services\" + name,
                            "Windows service that runs a file in the install folder", 1);
                    }
                }
                catch
                {
                    // Skip this service.
                }
            }
        }
        catch
        {
            // Skip.
        }
    }
}
