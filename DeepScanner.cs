using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CleanUninstaller;

// What can only be learned BEFORE the uninstaller runs: the names of the program's executables.
public sealed record TraceProfile(IReadOnlyList<string> ExeNames)
{
    public static TraceProfile Capture(InstalledProgram p, IReadOnlyList<InstalledProgram> installed)
    {
        var names = new List<string>();
        try
        {
            var folder = ProgramFolders.Resolve(p, installed);
            if (folder.IsExclusive && Directory.Exists(folder.Root))
            {
                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    MaxRecursionDepth = 4,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint,
                };
                // Generic helper names are shared by many programs and prove nothing.
                names = Directory.EnumerateFiles(folder.Root, "*.exe", options)
                    .Select(f => Path.GetFileName(f))
                    .Where(n => !Regex.IsMatch(n,
                        "unins|setup|install|update|crash|redist|helper|^launcher|dxwebsetup|dotnet|7z|python|java|node",
                        RegexOptions.IgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(40)
                    .ToList();
            }
        }
        catch
        {
            // Without executable names the scan still works.
        }
        return new TraceProfile(names);
    }
}

// READ-ONLY. The places searched beyond the basic ones.
public static partial class ResidueScanner
{
    private static readonly HashSet<string> GenericNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "common", "games", "game", "bin", "binaries", "app", "apps", "application", "data", "temp",
        "launcher", "update", "client", "program", "programs", "system", "tools", "setup",
    };

    private const int MaxRegistryHits = 400;

    // Names the program may use for its folders and keys.
    private static List<string> NameKeys(InstalledProgram p, ProgramFolder folder,
                                         IReadOnlyList<InstalledProgram> installed)
    {
        var keys = new List<string> { Normalize(p.Name) };
        if (folder.IsExclusive) keys.Add(Normalize(Path.GetFileName(folder.Root)));

        // If another installed program has the same name (e.g. another version), names prove nothing.
        var taken = installed.Where(o => o.Id != p.Id).Select(o => Normalize(o.Name)).ToHashSet();

        return keys
            .Where(k => k.Length >= 4 && !GenericNames.Contains(k) && !NeverMatchNames.Contains(k) && !taken.Contains(k))
            .Distinct()
            .ToList();
    }

    // ---------- Folders and files by name ----------

    private static void ScanNamedLocations(List<string> keys, string publisherKey,
                                           List<string> otherFolders, Collector c)
    {
        var local = Folder(Environment.SpecialFolder.LocalApplicationData);
        var profile = Folder(Environment.SpecialFolder.UserProfile);
        var documents = Folder(Environment.SpecialFolder.MyDocuments);
        var programData = Folder(Environment.SpecialFolder.CommonApplicationData);

        var places = new List<(string Dir, string Label, bool UserData)>
        {
            (Folder(Environment.SpecialFolder.ProgramFiles), "Program Files", false),
            (Folder(Environment.SpecialFolder.ProgramFilesX86), "Program Files (x86)", false),
            (Folder(Environment.SpecialFolder.CommonProgramFiles), "Common Files", false),
            (Folder(Environment.SpecialFolder.CommonProgramFilesX86), "Common Files (x86)", false),
            (Join(local, "Programs"), @"AppData\Local\Programs", false),
            (Folder(Environment.SpecialFolder.Programs), "Start Menu", false),
            (Folder(Environment.SpecialFolder.CommonPrograms), "Start Menu (all users)", false),
            (Join(local, "VirtualStore", "Program Files"), "VirtualStore", false),
            (Join(local, "VirtualStore", "Program Files (x86)"), "VirtualStore", false),
            (programData, "ProgramData", true),
            (Folder(Environment.SpecialFolder.ApplicationData), @"AppData\Roaming", true),
            (local, @"AppData\Local", true),
            (Join(profile, "AppData", "LocalLow"), @"AppData\LocalLow", true),
            (profile, "your user folder", true),
            (documents, "Documents", true),
            (Join(documents, "My Games"), @"Documents\My Games", true),
            (Join(profile, "Saved Games"), "Saved Games", true),
            (Folder(Environment.SpecialFolder.CommonDocuments), "Public Documents", true),
        };

        // Every internal disk: its first level and the usual game and program folders.
        try
        {
            var system = Path.GetPathRoot(Folder(Environment.SpecialFolder.Windows));
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            {
                var root = drive.RootDirectory.FullName;
                places.Add((root, "disk " + root, false));
                places.Add((Join(root, "Games"), "Games folder", false));
                places.Add((Join(root, "SteamLibrary", "steamapps", "common"), "Steam library", false));
                if (!string.Equals(root, system, StringComparison.OrdinalIgnoreCase))
                {
                    places.Add((Join(root, "Program Files"), "Program Files on " + root, false));
                    places.Add((Join(root, "Program Files (x86)"), "Program Files (x86) on " + root, false));
                }
            }
        }
        catch
        {
            // A disk that cannot be read is skipped.
        }

        foreach (var (dir, label, userData) in places)
        {
            if (dir.Length == 0 || !Directory.Exists(dir)) continue;

            foreach (var sub in SafeDirectories(dir))
            {
                var name = Normalize(Path.GetFileName(sub));
                if (keys.Contains(name))
                {
                    AddNamedFolder(sub, label, userData, otherFolders, c);
                }
                else if (publisherKey.Length >= 3 && name == publisherKey)
                {
                    // Publisher\Program
                    foreach (var child in SafeDirectories(sub))
                    {
                        if (keys.Contains(Normalize(Path.GetFileName(child))))
                            AddNamedFolder(child, label + " (publisher folder)", userData, otherFolders, c);
                    }
                }
            }
        }
    }

    private static void AddNamedFolder(string path, string label, bool userData,
                                       List<string> otherFolders, Collector c)
    {
        // Never offer a folder that is, or contains, another installed program.
        if (otherFolders.Any(o => o.Equals(path, StringComparison.OrdinalIgnoreCase)
                                  || o.StartsWith(path + @"\", StringComparison.OrdinalIgnoreCase))) return;

        if (userData)
            c.Add(ResidueKind.Folder, path,
                "Folder in " + label + " named like the app (name match only); may hold your settings or saves",
                3, personal: true);
        else
            c.Add(ResidueKind.Folder, path,
                "Folder in " + label + " named like the app (name match only, not proof)", 2);
    }

    private static string Join(string first, params string[] rest) =>
        first.Length == 0 ? "" : Path.Combine(rest.Prepend(first).ToArray());

    // ---------- Partial names ("HITMAN World of Assassination" leaves "hitman", "HITMAN3") ----------

    private static readonly HashSet<string> CommonWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "windows", "office", "studio", "driver", "drivers", "launcher", "manager", "player", "client", "update",
        "service", "services", "system", "battle", "network", "creative", "adobe", "microsoft", "google",
        "mozilla", "visual", "native", "remote", "desktop", "control", "center", "security", "software",
        "download", "installer", "runtime", "framework", "extension", "platform",
    };

    // The names a program's leftovers often use: its first word, and the names of its executables.
    private static List<string> LooseKeys(InstalledProgram p, TraceProfile traces,
                                          IReadOnlyList<InstalledProgram> installed, string publisherKey)
    {
        var keys = new List<string>();

        var first = Normalize(System.Text.RegularExpressions.Regex.Match(p.Name ?? "", "[A-Za-z0-9]+").Value);
        var words = (p.Name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        if (words >= 2) keys.Add(first);

        foreach (var exe in traces.ExeNames) keys.Add(Normalize(Path.GetFileNameWithoutExtension(exe)));

        // Another installed app that starts the same way makes the name ambiguous.
        var others = installed.Where(o => o.Id != p.Id)
            .Select(o => Normalize(System.Text.RegularExpressions.Regex.Match(o.Name ?? "", "[A-Za-z0-9]+").Value))
            .ToHashSet();

        return keys
            .Where(k => k.Length >= 6 && !GenericNames.Contains(k) && !NeverMatchNames.Contains(k)
                        && !CommonWords.Contains(k) && k != publisherKey && !others.Contains(k)
                        && !others.Any(o => o.Length >= 6 && k.StartsWith(o, StringComparison.Ordinal)))
            .Distinct()
            .ToList();
    }

    // Folders named exactly like such a word (or the word and a number: HITMAN3), and loose files
    // (crash dumps, logs) that start with it. Always weak evidence: nothing is selected for removal.
    private static void ScanLooseNames(List<string> loose, List<string> keys, string publisherKey,
                                       List<string> otherFolders, Collector c)
    {
        if (loose.Count == 0) return;

        var local = Folder(Environment.SpecialFolder.LocalApplicationData);
        var profile = Folder(Environment.SpecialFolder.UserProfile);
        var documents = Folder(Environment.SpecialFolder.MyDocuments);

        var places = new (string Dir, string Label)[]
        {
            (Folder(Environment.SpecialFolder.CommonApplicationData), "ProgramData"),
            (Folder(Environment.SpecialFolder.ApplicationData), @"AppData\Roaming"),
            (local, @"AppData\Local"),
            (Join(profile, "AppData", "LocalLow"), @"AppData\LocalLow"),
            (profile, "your user folder"),
            (documents, "Documents"),
            (Join(documents, "My Games"), @"Documents\My Games"),
            (Join(profile, "Saved Games"), "Saved Games"),
        };

        bool Same(string name, bool allowNumber)
        {
            var n = Normalize(name);
            if (keys.Contains(n)) return false; // the exact-name search already handles it
            foreach (var k in loose)
            {
                if (n == k) return true;
                if (allowNumber && n.StartsWith(k, StringComparison.Ordinal)
                    && n.Length > k.Length && n.Skip(k.Length).All(char.IsDigit)) return true;
            }
            return false;
        }

        void AddLoose(string path, string label)
        {
            if (otherFolders.Any(o => o.Equals(path, StringComparison.OrdinalIgnoreCase)
                                      || o.StartsWith(path + @"\", StringComparison.OrdinalIgnoreCase))) return;
            c.Add(ResidueKind.Folder, path,
                "Folder in " + label + " named like part of the app's name (weak match); may hold your settings or saves",
                3, personal: true);
        }

        foreach (var (dir, label) in places)
        {
            if (dir.Length == 0 || !Directory.Exists(dir)) continue;
            foreach (var sub in SafeDirectories(dir))
            {
                var name = Path.GetFileName(sub);
                if (Same(name, false)) AddLoose(sub, label);
                else if (publisherKey.Length >= 3 && Normalize(name) == publisherKey)
                {
                    foreach (var child in SafeDirectories(sub))
                        if (Same(Path.GetFileName(child), true)) AddLoose(child, label + " (publisher folder)");
                }
            }
        }

        // Loose files: crash dumps, NVIDIA and temporary logs.
        var folders = new[]
        {
            Join(local, "CrashDumps"),
            Join(local, "NVIDIA Corporation", "GfeSDK"),
            Path.GetTempPath().TrimEnd('\\'),
        };
        foreach (var folder in folders)
        {
            foreach (var entry in SafeEntries(folder))
            {
                if (Directory.Exists(entry)) continue;
                var file = Path.GetFileName(entry).ToLowerInvariant();
                foreach (var k in loose)
                {
                    if (file.StartsWith(k, StringComparison.Ordinal) && file.Length > k.Length
                        && !char.IsLetter(file[k.Length]))
                    {
                        c.Add(ResidueKind.File, entry, "File named like part of the app's name (weak match)", 2);
                        break;
                    }
                }
            }
        }
    }

    // ---------- Temporary files, crash reports, prefetch ----------

    private static void ScanTemporary(List<string> keys, TraceProfile traces, Collector c)
    {
        var local = Folder(Environment.SpecialFolder.LocalApplicationData);
        var windows = Folder(Environment.SpecialFolder.Windows);
        var programData = Folder(Environment.SpecialFolder.CommonApplicationData);

        foreach (var temp in new[] { Path.GetTempPath().TrimEnd('\\'), Join(windows, "Temp") })
        {
            foreach (var entry in SafeEntries(temp))
            {
                var name = Normalize(Path.GetFileNameWithoutExtension(entry));
                if (keys.Any(k => name == k || (k.Length >= 6 && name.StartsWith(k, StringComparison.Ordinal))))
                    c.Add(KindOf(entry), entry, "Temporary item named like the app", 2);
            }
        }

        var reports = new[]
        {
            Join(local, "Microsoft", "Windows", "WER", "ReportArchive"),
            Join(local, "Microsoft", "Windows", "WER", "ReportQueue"),
            Join(programData, "Microsoft", "Windows", "WER", "ReportArchive"),
            Join(programData, "Microsoft", "Windows", "WER", "ReportQueue"),
        };

        foreach (var exe in traces.ExeNames)
        {
            foreach (var dump in SafeEntries(Join(local, "CrashDumps"))
                         .Where(f => Path.GetFileName(f).StartsWith(exe + ".", StringComparison.OrdinalIgnoreCase)))
                c.Add(ResidueKind.File, dump, "Crash dump of " + exe, 2);

            foreach (var report in reports.SelectMany(r => SafeEntries(r))
                         .Where(f => Path.GetFileName(f).Contains("_" + exe + "_", StringComparison.OrdinalIgnoreCase)))
                c.Add(KindOf(report), report, "Windows error report about " + exe, 2);

            // Windows usually lets only administrators read this folder.
            foreach (var trace in SafeEntries(Join(windows, "Prefetch"))
                         .Where(f => Path.GetFileName(f).StartsWith(exe + "-", StringComparison.OrdinalIgnoreCase)))
                c.Add(ResidueKind.File, trace, "Windows start-up cache of " + exe, 2);
        }
    }

    private static ResidueKind KindOf(string path) =>
        Directory.Exists(path) ? ResidueKind.Folder : ResidueKind.File;

    private static List<string> SafeEntries(string dir)
    {
        try { return dir.Length > 0 && Directory.Exists(dir) ? Directory.EnumerateFileSystemEntries(dir).ToList() : new(); }
        catch { return new(); }
    }

    // ---------- Shortcuts, wherever they are ----------

    private static void ScanShortcuts(List<string> keys, Func<string?, bool> own, string steamId, Collector c)
    {
        var roaming = Folder(Environment.SpecialFolder.ApplicationData);
        var places = new[]
        {
            Folder(Environment.SpecialFolder.Desktop),
            Folder(Environment.SpecialFolder.CommonDesktopDirectory),
            Folder(Environment.SpecialFolder.StartMenu),
            Folder(Environment.SpecialFolder.CommonStartMenu),
            Join(roaming, "Microsoft", "Internet Explorer", "Quick Launch"), // includes pinned taskbar items
            Folder(Environment.SpecialFolder.Recent),
        };

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            MaxRecursionDepth = 5,
            IgnoreInaccessible = true,
        };

        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        var shell = shellType is null ? null : Activator.CreateInstance(shellType);

        foreach (var place in places.Where(d => d.Length > 0 && Directory.Exists(d)))
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(place, "*", options))
                {
                    var extension = Path.GetExtension(file).ToLowerInvariant();
                    if (extension is not (".lnk" or ".url")) continue;

                    if (extension == ".lnk" && own(ShortcutTarget(shell, file)))
                        c.Add(ResidueKind.File, file, "Shortcut that opens a file of the app", 1);
                    else if (extension == ".url" && steamId.Length > 0 && IsSteamShortcut(file, steamId))
                        c.Add(ResidueKind.File, file, "Steam shortcut to this game", 1);
                    else if (keys.Contains(Normalize(Path.GetFileNameWithoutExtension(file))))
                        c.Add(ResidueKind.File, file, "Shortcut named like the app (name match only, not proof)", 2);
                }
            }
            catch
            {
                // Skip this place.
            }
        }
    }

    private static string? ShortcutTarget(object? shell, string file)
    {
        if (shell is null) return null;
        try
        {
            // Opening a shortcut this way only reads it; it is never saved.
            var link = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell,
                new object[] { file });
            return link?.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, link, null) as string;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsSteamShortcut(string file, string steamId)
    {
        try { return Regex.IsMatch(File.ReadAllText(file), @"steam://rungameid/" + steamId + @"(\D|$)"); }
        catch { return false; }
    }

    // ---------- Steam games ----------

    private static void ScanSteam(string steamId, string installLocation, Collector c)
    {
        if (steamId.Length == 0) return;

        var gameFolder = ProgramFolders.CleanPath(installLocation);
        foreach (var library in SteamLibraries.Find())
        {
            var apps = Path.Combine(library, "steamapps");
            var leftovers = new (string Path, string Reason)[]
            {
                (Join(apps, "shadercache", steamId), "Steam shader cache of this game"),
                (Join(apps, "compatdata", steamId), "Steam compatibility data of this game"),
                (Join(apps, "downloading", steamId), "Unfinished Steam download of this game"),
                (Join(apps, "temp", steamId), "Steam temporary files of this game"),
                (Join(apps, "workshop", "content", steamId), "Workshop content of this game"),
                (Join(apps, "workshop", "appworkshop_" + steamId + ".acf"), "Workshop record of this game"),
            };
            foreach (var (path, reason) in leftovers)
            {
                if (Directory.Exists(path) || File.Exists(path)) c.Add(KindOf(path), path, reason, 1);
            }

            // Cloud saves and settings live in the main Steam folder.
            foreach (var user in SafeDirectories(Path.Combine(library, "userdata")))
            {
                var saves = Path.Combine(user, steamId);
                if (Directory.Exists(saves))
                    c.Add(ResidueKind.Folder, saves, "Your Steam saves and settings for this game", 3, personal: true);
            }
        }

        if (gameFolder.Length > 0 && Directory.Exists(gameFolder))
            c.Add(ResidueKind.Folder, gameFolder, "Game folder left by Steam", 1);

        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\Apps\" + steamId);
        if (key is not null)
            c.Add(ResidueKind.RegistryKey, @"HKCU\Software\Valve\Steam\Apps\" + steamId, "Steam's record of this game", 1);
    }

    // ---------- The whole registry ----------

    private sealed class RegistrySearch
    {
        public required Func<string?, bool> Own { get; init; }
        public required List<string> ExeNames { get; init; }
        public required string ProductCode { get; init; }
        public required Collector Found { get; init; }
        public int Hits;
    }

    private static void ScanWholeRegistry(Func<string?, bool> own, TraceProfile traces, string keyName, Collector c)
    {
        var search = new RegistrySearch
        {
            Own = own,
            ExeNames = traces.ExeNames.ToList(),
            ProductCode = Guid.TryParse(keyName, out _) ? keyName : "",
            Found = c,
        };

        var starts = new (RegistryHive Hive, string Path)[]
        {
            (RegistryHive.CurrentUser, "Software"),
            (RegistryHive.CurrentUser, "Environment"),
            (RegistryHive.LocalMachine, "SOFTWARE"), // includes WOW6432Node and Classes
            (RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\EventLog"),
            (RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules"),
            (RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment"),
        };

        foreach (var (hive, path) in starts)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(path);
                if (key is not null) Walk(key, HiveName(hive) + @"\" + path, 0, search);
            }
            catch
            {
                // Not readable without administrator rights.
            }
        }
    }

    private static void Walk(RegistryKey key, string path, int depth, RegistrySearch s)
    {
        if (s.Hits >= MaxRegistryHits || depth > 12) return;
        // Windows' own servicing database: huge and never a program's leftover.
        if (path.EndsWith(@"\Component Based Servicing", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(@"\SideBySide", StringComparison.OrdinalIgnoreCase)) return;

        var leaf = path.Substring(path.LastIndexOf('\\') + 1);

        if (s.ProductCode.Length > 0 && leaf.Equals(s.ProductCode, StringComparison.OrdinalIgnoreCase))
            Hit(s, ResidueKind.RegistryKey, path, "Key with the app's installer code", 1);

        if (s.ExeNames.Any(e => (path.EndsWith(@"\Classes\Applications\" + e, StringComparison.OrdinalIgnoreCase))
                                || (path.Contains(@"\Microsoft\Tracing\", StringComparison.OrdinalIgnoreCase)
                                    && leaf.StartsWith(Path.GetFileNameWithoutExtension(e) + "_RAS", StringComparison.OrdinalIgnoreCase))))
            Hit(s, ResidueKind.RegistryKey, path, "Key named like one of the app's executables", 2);

        try
        {
            if (path.Contains(@"\Schedule\TaskCache\Tasks\", StringComparison.OrdinalIgnoreCase))
            {
                if (key.GetValue("Actions") is byte[] actions && MentionsInBytes(actions, s.Own))
                    Hit(s, ResidueKind.ScheduledTask, "Task Scheduler: " + (key.GetValue("Path") as string ?? leaf),
                        "Scheduled task that runs a file of the app", 1);
            }

            foreach (var valueName in key.GetValueNames())
            {
                var data = key.GetValue(valueName) switch
                {
                    string text => text,
                    string[] list => string.Join(";", list),
                    _ => "",
                };
                if (data.Contains('%')) data = Environment.ExpandEnvironmentVariables(data);

                if (s.Own(data) || s.Own(valueName)) Report(s, path, valueName, data);
            }

            foreach (var name in key.GetSubKeyNames())
            {
                try
                {
                    using var sub = key.OpenSubKey(name);
                    if (sub is not null) Walk(sub, path + @"\" + name, depth + 1, s);
                }
                catch
                {
                    // Protected key: skip it.
                }
            }
        }
        catch
        {
            // Unreadable key: skip it.
        }
    }

    private static bool MentionsInBytes(byte[] bytes, Func<string?, bool> own)
    {
        // Task actions store the program path as UTF-16 text inside binary data.
        for (var offset = 0; offset < 2 && offset < bytes.Length; offset++)
        {
            var text = Encoding.Unicode.GetString(bytes, offset, bytes.Length - offset);
            foreach (Match m in Regex.Matches(text, @"[A-Za-z]:\\[^\x00-\x1F""<>|]+"))
            {
                if (own(m.Value)) return true;
            }
        }
        return false;
    }

    // Describes a registry value that mentions the program's folder.
    private static void Report(RegistrySearch s, string path, string valueName, string data)
    {
        var entry = path + "   [value: " + (valueName.Length > 0 ? valueName : "(default)") + "]";

        if (path.EndsWith(@"\FirewallRules", StringComparison.OrdinalIgnoreCase))
        {
            Hit(s, ResidueKind.FirewallRule, entry, "Firewall rule for a file of the app", 1);
        }
        else if (path.EndsWith(@"\InprocServer32", StringComparison.OrdinalIgnoreCase)
                 || path.EndsWith(@"\LocalServer32", StringComparison.OrdinalIgnoreCase))
        {
            Hit(s, ResidueKind.RegistryKey, path.Substring(0, path.LastIndexOf('\\')),
                "Windows component registration that loads a file of the app", 1);
        }
        else if (path.Contains(@"\App Paths\", StringComparison.OrdinalIgnoreCase))
        {
            Hit(s, ResidueKind.RegistryKey, path, "App Paths entry that points into the install folder", 1);
        }
        else if (valueName.Equals("Path", StringComparison.OrdinalIgnoreCase)
                 && path.EndsWith("Environment", StringComparison.OrdinalIgnoreCase))
        {
            Hit(s, ResidueKind.PathEntry, entry,
                "The PATH variable lists the app's folder: only that part is removed", 1);
        }
        else
        {
            Hit(s, ResidueKind.RegistryKey, entry, "Registry value that points into the app's folder", 1);
        }
    }

    private static void Hit(RegistrySearch s, ResidueKind kind, string location, string reason, int risk)
    {
        s.Hits++;
        s.Found.Add(kind, location, reason, risk);
    }
}
