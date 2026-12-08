using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CleanUninstaller;

// Result of looking for a program's own folder.
internal sealed record ProgramFolder(string Root, bool Shared, bool ContainsOthers, List<string> OtherRoots)
{
    // True only when everything in the folder can be attributed to this program.
    public bool IsExclusive => Root.Length > 0 && !Shared && !ContainsOthers;
}

// READ-ONLY. Decides which folder belongs to a program, and whether a launcher handles its removal.
internal static class ProgramFolders
{
    private static readonly Dictionary<string, string> LauncherFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["steam.exe"] = "Steam",
        ["upc.exe"] = "Ubisoft Connect",
        ["uplay.exe"] = "Ubisoft Connect",
        ["ubisoftconnect.exe"] = "Ubisoft Connect",
        ["epicgameslauncher.exe"] = "Epic Games Launcher",
        ["eadesktop.exe"] = "EA app",
        ["ealauncher.exe"] = "EA app",
        ["origin.exe"] = "Origin",
        ["battle.net.exe"] = "Battle.net",
        ["riotclientservices.exe"] = "Riot Client",
        ["galaxyclient.exe"] = "GOG Galaxy",
    };

    // Name of the launcher that handles the removal, or "" for a normal uninstaller.
    public static string LauncherName(InstalledProgram p)
    {
        var (exe, _) = UninstallRunner.Split(p.UninstallCommand);
        if (LauncherFiles.TryGetValue(FileName(exe), out var name)) return name;
        if (p.KeyName.StartsWith("Steam App ", StringComparison.OrdinalIgnoreCase)) return "Steam";
        return p.UninstallCommand.Contains("://", StringComparison.Ordinal) ? "its launcher" : "";
    }

    public static ProgramFolder Resolve(InstalledProgram p, IReadOnlyList<InstalledProgram> all)
    {
        var root = CleanPath(p.InstallLocation);
        var guessed = false;

        // Fallback: the folder of the uninstaller. Never for launchers: that folder is the launcher's.
        if (root.Length == 0 && LauncherName(p).Length == 0)
        {
            root = UninstallerFolder(p);
            guessed = true;
        }

        var others = all
            .Where(o => o.Id != p.Id)
            .Select(OwnPath)
            .Where(path => path.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (!IsSafeRoot(root)) return new ProgramFolder("", false, false, others);

        var shared = others.Any(o => o.Equals(root, StringComparison.OrdinalIgnoreCase));
        var inside = others.Where(o => o.StartsWith(root + @"\", StringComparison.OrdinalIgnoreCase)).ToList();

        // A guessed folder that other programs also use is not this program's folder.
        if (guessed && (shared || inside.Count > 0)) return new ProgramFolder("", false, false, others);

        return new ProgramFolder(root, shared, inside.Count > 0, inside);
    }

    // The folders of all the other installed programs.
    public static List<string> OtherFolders(InstalledProgram p, IReadOnlyList<InstalledProgram> all) =>
        all.Where(o => o.Id != p.Id).Select(o => OwnPath(o)).Where(path => path.Length > 0).ToList();

    internal static string OwnPath(InstalledProgram p)
    {
        var path = CleanPath(p.InstallLocation);
        if (path.Length > 0) return path;
        return LauncherName(p).Length == 0 ? UninstallerFolder(p) : "";
    }

    private static string UninstallerFolder(InstalledProgram p)
    {
        var (exe, _) = UninstallRunner.Split(p.UninstallCommand);
        if (exe.Length == 0 || FileName(exe).StartsWith("msiexec", StringComparison.OrdinalIgnoreCase)) return "";
        try { return CleanPath(Path.GetDirectoryName(exe)); }
        catch { return ""; }
    }

    private static string FileName(string path)
    {
        try { return Path.GetFileName(path); }
        catch { return ""; }
    }

    internal static string CleanPath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        try
        {
            var s = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
            if (!Path.IsPathFullyQualified(s) || s.StartsWith(@"\\", StringComparison.Ordinal)) return "";
            return Path.GetFullPath(s).TrimEnd('\\');
        }
        catch
        {
            return "";
        }
    }

    // Never treat a system or generic folder as "the program's folder".
    private static bool IsSafeRoot(string path)
    {
        if (path.Length == 0) return false;
        if (path.Split('\\', StringSplitOptions.RemoveEmptyEntries).Length < 2) return false; // drive root
        if (ProtectionPolicy.IsProtectedLocation(path + @"\")) return false;

        var folders = new[]
        {
            Environment.SpecialFolder.Windows,
            Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonProgramFiles,
            Environment.SpecialFolder.CommonProgramFilesX86,
            Environment.SpecialFolder.CommonApplicationData,
            Environment.SpecialFolder.UserProfile,
            Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.Desktop,
            Environment.SpecialFolder.MyDocuments,
        };

        return !folders
            .Select(f => Environment.GetFolderPath(f).TrimEnd('\\'))
            .Any(b => b.Length > 0 && path.Equals(b, StringComparison.OrdinalIgnoreCase));
    }
}
