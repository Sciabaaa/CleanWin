using System;
using System.IO;
using System.Linq;

namespace CleanUninstaller;

// Working:  the program can be removed with its own uninstaller.
// Broken:   the uninstaller is missing, but some files may still be there.
// Orphaned: only the entry in the list of installed programs is left.
// Offline:  it is on a drive that is not connected: nothing can be said, so nothing is removed.
public enum ProgramHealth { Working, Broken, Orphaned, Offline }

// READ-ONLY. Decides in which state a program is.
internal static class ProgramHealthCheck
{
    public static ProgramHealth Examine(string command, string installLocation, string displayIcon)
    {
        if (!IsUninstallerMissing(command)) return ProgramHealth.Working;

        var exe = command.Length > 0 ? UninstallRunner.Split(command).Exe : "";
        var icon = IconLoader.ParseIconPath(displayIcon).File;
        var rawLocation = Environment.ExpandEnvironmentVariables(installLocation.Trim().Trim('"'));

        if (IsUnreachable(exe) || IsUnreachable(rawLocation) || IsUnreachable(icon)) return ProgramHealth.Offline;

        var location = ProgramFolders.CleanPath(installLocation);
        var uninstallerFolder = "";
        var exePath = ProgramFolders.CleanPath(exe);
        if (exePath.Length > 0) uninstallerFolder = Path.GetDirectoryName(exePath) ?? "";

        // An icon inside the Windows folder says nothing about the program's own files.
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (icon.StartsWith(windows + @"\", StringComparison.OrdinalIgnoreCase)) icon = "";

        // No place is known: we cannot claim that the files are gone.
        if (location.Length == 0 && uninstallerFolder.Length == 0 && icon.Length == 0) return ProgramHealth.Broken;

        return HasFiles(location) || HasFiles(uninstallerFolder) || (icon.Length > 0 && File.Exists(icon))
            ? ProgramHealth.Broken
            : ProgramHealth.Orphaned;
    }

    private static bool IsUninstallerMissing(string command)
    {
        if (command.Length == 0) return true;
        if (command.Contains("://", StringComparison.Ordinal)) return false;

        var (exe, _) = UninstallRunner.Split(command);
        try
        {
            // Only a full path can be checked; names like "msiexec" are found by Windows itself.
            return Path.IsPathFullyQualified(exe)
                   && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                   && !Path.GetFileName(exe).StartsWith("msiexec", StringComparison.OrdinalIgnoreCase)
                   && !File.Exists(exe)
                   && !ExistsUnquoted(command);
        }
        catch
        {
            return false;
        }
    }

    // Without quotes, a folder such as "My.exe tools" can cut the path too early: try every ".exe".
    private static bool ExistsUnquoted(string command)
    {
        if (command.StartsWith('"')) return false;

        var text = Environment.ExpandEnvironmentVariables(command);
        for (var i = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
             i >= 0;
             i = text.IndexOf(".exe", i + 4, StringComparison.OrdinalIgnoreCase))
        {
            if (File.Exists(text.Substring(0, i + 4))) return true;
        }
        return false;
    }

    // A disconnected or locked drive, or a network path.
    private static bool IsUnreachable(string path)
    {
        if (path.Length == 0) return false;
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return true;
        if (!Path.IsPathFullyQualified(path)) return false;

        var root = Path.GetPathRoot(path);
        return !string.IsNullOrEmpty(root) && !Directory.Exists(root);
    }

    private static bool HasFiles(string folder)
    {
        if (folder.Length == 0) return false;
        try
        {
            if (!Directory.Exists(folder)) return false;
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
            };
            return Directory.EnumerateFiles(folder, "*", options).Any();
        }
        catch
        {
            return true; // if unsure, assume they are there
        }
    }
}
