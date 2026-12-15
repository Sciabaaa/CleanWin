using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CleanUninstaller;

// The last line of defence. Everything is checked again here, right before it is removed.
// Each method returns "" when removal is allowed, otherwise the reason why it is refused.
internal sealed class SafetyGuard
{
    private readonly List<string> _programFolders;
    private readonly HashSet<string> _programNames;

    // removing: the broken program being cleaned up. It is still listed, but its folder is not "in use".
    public SafetyGuard(string removing = "")
    {
        var installed = ProgramScanner.Scan() // fresh: something may have been installed meanwhile
            .Where(p => p.Id != removing).ToList();
        _programFolders = installed.Select(p => ProgramFolders.OwnPath(p))
            .Where(f => f.Length > 0).ToList();
        _programNames = installed.Select(p => ResidueScanner.Normalize(p.Name))
            .Where(n => n.Length >= 4).ToHashSet();
    }

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    private static bool Under(string path, string parent) =>
        parent.Length > 0 && path.StartsWith(parent + @"\", StringComparison.OrdinalIgnoreCase);

    public string CheckPath(string location)
    {
        var path = ProgramFolders.CleanPath(location);
        if (path.Length == 0 || !Same(path, location.TrimEnd('\\'))) return "Not a clean local path";

        var parts = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return "A whole disk is never removed";

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var disposable = Under(path, windows + @"\Temp") || Under(path, windows + @"\Prefetch");
        if ((Same(path, windows) || Under(path, windows)) && !disposable) return "Windows folder";
        if (!disposable && ProtectionPolicy.IsProtectedLocation(path + @"\")) return "Protected location";

        // No system or personal folder, nor anything that contains one.
        foreach (var special in Enum.GetValues<Environment.SpecialFolder>())
        {
            var folder = Environment.GetFolderPath(special).TrimEnd('\\');
            if (folder.Length > 0 && (Same(path, folder) || Under(folder, path))) return "System or personal folder";
        }

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var shared = new[]
        {
            Path.Combine(profile, "AppData"), Path.Combine(profile, "AppData", "LocalLow"),
            Path.Combine(profile, "Downloads"), Path.Combine(profile, "Saved Games"),
            Path.GetTempPath().TrimEnd('\\'), windows + @"\Temp", windows + @"\Prefetch",
        };
        if (shared.Any(s => Same(path, s) || Under(s, path))) return "Shared folder";

        var last = parts[^1];
        if (new[] { "steamapps", "common", "userdata", "Games", "SteamLibrary", "Program Files",
                    "Program Files (x86)", "Common Files", "Users" }.Contains(last, StringComparer.OrdinalIgnoreCase))
            return "Shared folder";

        if (Quarantine.IsOwnFolder(path)) return "CleanWin's own folder";
        if (_programFolders.Any(f => Same(f, path) || Under(f, path))) return "Used by an installed app";

        return "";
    }

    // path is "HKCU\..." or "HKLM\..."
    public string CheckRegistryKey(string path)
    {
        var parts = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || (parts[0] != "HKCU" && parts[0] != "HKLM")) return "Too close to the registry root";
        if (!Same(parts[1], "Software")) return "Only software keys can be removed";

        // Containers that many programs share.
        var last = parts[^1];
        if (new[] { "Software", "Microsoft", "Windows", "Windows NT", "CurrentVersion", "Classes", "CLSID",
                    "WOW6432Node", "Uninstall", "Run", "RunOnce", "App Paths", "Policies", "Applications",
                    "Interface", "TypeLib", "Tracing", "Explorer" }.Contains(last, StringComparer.OrdinalIgnoreCase))
            return "Shared registry key";

        // Inside Microsoft's own branch only per-program entries may go.
        if (parts.Skip(2).Take(2).Contains("Microsoft", StringComparer.OrdinalIgnoreCase))
        {
            var parent = parts[^2];
            if (!new[] { "Uninstall", "App Paths", "Tracing" }.Contains(parent, StringComparer.OrdinalIgnoreCase))
                return "Windows registry key";
        }

        try
        {
            using var key = Quarantine.OpenKey(path, writable: false);
            if (key is not null && key.GetSubKeyNames().Any(n => _programNames.Contains(ResidueScanner.Normalize(n))))
                return "Contains another installed app";
        }
        catch
        {
            return "Cannot be read";
        }
        return "";
    }

    public string CheckRegistryValue(string keyPath, string valueName)
    {
        if (!keyPath.StartsWith(@"HKCU\", StringComparison.Ordinal) && !keyPath.StartsWith(@"HKLM\", StringComparison.Ordinal))
            return "Unknown registry hive";
        if (keyPath.Contains(@"\CurrentControlSet\", StringComparison.OrdinalIgnoreCase))
            return "System settings are not removed";
        if (keyPath.Contains(@"\Winlogon", StringComparison.OrdinalIgnoreCase)
            || keyPath.Contains(@"\Image File Execution Options", StringComparison.OrdinalIgnoreCase)
            || valueName.Equals("AppInit_DLLs", StringComparison.OrdinalIgnoreCase))
            return "Windows needs this value to start apps";
        if (keyPath.EndsWith("Environment", StringComparison.OrdinalIgnoreCase)) return "Environment variables are not edited";

        // With administrator rights Windows' own machine-wide settings would be writable: keep out of them.
        var parts = keyPath.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 2 && parts[0] == "HKLM"
            && (parts.Skip(2).Take(2).Contains("Microsoft", StringComparer.OrdinalIgnoreCase)
                || Same(parts[2], "Policies")))
        {
            var perProgram = new[] { "Run", "RunOnce", "SharedDLLs" }.Contains(parts[^1], StringComparer.OrdinalIgnoreCase)
                             || keyPath.Contains(@"\App Paths\", StringComparison.OrdinalIgnoreCase)
                             || keyPath.Contains(@"\Uninstall\", StringComparison.OrdinalIgnoreCase)
                             || Quarantine.IsOneRecordList(keyPath);
            // Windows Installer notes every folder an app created: the value's name is the folder.
            if (!perProgram && keyPath.EndsWith(@"\CurrentVersion\Installer\Folders", StringComparison.OrdinalIgnoreCase))
                return CheckInstallerFolder(valueName);
            if (!perProgram) return "Windows registry value";
        }

        // Said at once, so such a value is never shown as ticked.
        using var key = Quarantine.OpenKey(keyPath, writable: false);

        // A record of Windows' caches may go only if no installed program appears in it.
        if (Quarantine.IsOneRecordList(keyPath))
        {
            var text = Environment.ExpandEnvironmentVariables(key?.GetValue(valueName) switch
            {
                string single => single,
                string[] lines => string.Join(";", lines),
                _ => "",
            });
            if (_programFolders.Any(f => text.Contains(f + @"\", StringComparison.OrdinalIgnoreCase)))
                return "Also mentions an installed app";
        }
        if (key?.GetValue(valueName) is string[] { Length: > 1 } && !Quarantine.IsOneRecordList(keyPath))
            return "This value is a list shared with other entries";
        return "";
    }

    // The note about a folder may go only if no installed app is in it, or around it.
    private string CheckInstallerFolder(string name)
    {
        var folder = name.TrimEnd('\\');
        var refusal = CheckPath(folder);
        if (refusal.Length > 0) return refusal;
        return _programFolders.Any(f => Under(f, folder)) ? "An installed app is inside this folder" : "";
    }

    private string CheckService(string location)
    {
        if (!location.StartsWith(SystemItems.ServicesKey, StringComparison.OrdinalIgnoreCase)) return "Not a service";
        var name = location.Substring(SystemItems.ServicesKey.Length);
        if (name.Length == 0 || name.Contains('\\') || name.Contains('"')) return "Not a service";

        using var key = Quarantine.OpenKey(location, writable: false);
        if (key is null) return "";
        if (key.GetValue("Type") is not int type || (type & 0xF) != 0 || (type & 0x30) == 0) return "Driver or unknown service";

        var image = Environment.ExpandEnvironmentVariables(key.GetValue("ImagePath") as string ?? "").TrimStart('"', ' ');
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!Regex.IsMatch(image, @"^[A-Za-z]:\\") || Under(image, windows)) return "Windows service";
        if (_programFolders.Any(f => Under(image, f))) return "Used by an installed app";
        return "";
    }

    private static string CheckTask(string location)
    {
        if (!location.StartsWith(SystemItems.TaskPrefix, StringComparison.Ordinal)) return "Not a task";
        var name = location.Substring(SystemItems.TaskPrefix.Length);
        if (!name.StartsWith('\\') || name.Contains("..") || name.Contains('"') || name.Contains('/')
            || name.Contains(@"\\")) return "Not a task name";
        return name.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase) ? "Windows task" : "";
    }

    private string CheckFirewallRule(string location)
    {
        var (path, name) = Quarantine.SplitRegistry(location);
        if (!Same(path, SystemItems.FirewallKey) || string.IsNullOrEmpty(name)
            || name.IndexOfAny(new[] { '*', '?', '[', ']' }) >= 0) return "Not a removable firewall rule";

        using var key = Quarantine.OpenKey(path, writable: false);
        if (key?.GetValue(name) is not string data) return "";

        var app = data.Split('|').FirstOrDefault(p => p.StartsWith("App=", StringComparison.OrdinalIgnoreCase));
        if (app is null) return "Windows firewall rule";
        var file = Environment.ExpandEnvironmentVariables(app.Substring(4));
        if (!Regex.IsMatch(file, @"^[A-Za-z]:\\")
            || Under(file, Environment.GetFolderPath(Environment.SpecialFolder.Windows))) return "Windows firewall rule";
        return _programFolders.Any(f => Under(file, f)) ? "Used by an installed app" : "";
    }

    private string CheckPathEntry(Residue r)
    {
        var (path, name) = Quarantine.SplitRegistry(r.Location);
        if (!(Same(path, SystemItems.UserEnvironmentKey) || Same(path, SystemItems.MachineEnvironmentKey))
            || name is null || !Same(name, "Path")) return "Only the PATH variable is edited";
        return CheckPath(r.Target); // the folder whose entries are cut out
    }

    // True if one of the folders above the item is a link (junction) that leads elsewhere.
    internal static bool GoesThroughLink(string path)
    {
        var parent = Path.GetDirectoryName(path);
        while (!string.IsNullOrEmpty(parent))
        {
            if (Directory.Exists(parent) && (File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0)
                return true;
            parent = Path.GetDirectoryName(parent);
        }
        return false;
    }

    public string Check(Residue r)
    {
        try { return CheckByKind(r); }
        catch { return "Cannot be read"; }
    }

    private string CheckByKind(Residue r)
    {
        if (r.SharedFolder) return "Other installed apps use it";

        switch (r.Kind)
        {
            case ResidueKind.Folder or ResidueKind.File: return CheckPath(r.Location);
            case ResidueKind.Service: return CheckService(r.Location);
            case ResidueKind.ScheduledTask: return CheckTask(r.Location);
            case ResidueKind.FirewallRule: return CheckFirewallRule(r.Location);
            case ResidueKind.PathEntry: return CheckPathEntry(r);
        }

        var (key, value) = Quarantine.SplitRegistry(r.Location);
        return value is null ? CheckRegistryKey(key) : CheckRegistryValue(key, value);
    }
}
