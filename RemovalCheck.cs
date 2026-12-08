using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CleanUninstaller;

// READ-ONLY. Steam keeps one "appmanifest_<id>.acf" file for every installed game.
internal static class SteamLibraries
{
    // The Steam number of a game, or "" if the program is not a Steam game.
    public static string AppId(string keyName, string uninstallCommand)
    {
        var match = Regex.Match(uninstallCommand, @"steam://uninstall/(\d+)", RegexOptions.IgnoreCase);
        if (!match.Success) match = Regex.Match(keyName, @"^Steam App (\d+)$", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : "";
    }

    // true / false when Steam's files answer; null when we cannot be sure (then Windows decides).
    public static bool? IsInstalled(string appId)
    {
        try
        {
            var libraries = Find();
            if (libraries.Count == 0) return null;

            var unreachable = false;
            foreach (var library in libraries)
            {
                var steamapps = Path.Combine(library, "steamapps");
                if (!Directory.Exists(steamapps)) unreachable = true; // e.g. a disconnected drive
                else if (File.Exists(Path.Combine(steamapps, "appmanifest_" + appId + ".acf"))) return true;
            }
            return unreachable ? null : false;
        }
        catch
        {
            return null;
        }
    }

    internal static List<string> Find()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        var main = ProgramFolders.CleanPath((key?.GetValue("SteamPath") as string)?.Replace('/', '\\'));
        if (main.Length == 0) return new List<string>();

        var list = new List<string> { main };
        var index = Path.Combine(main, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(index)) return new List<string>(); // without the index we cannot know all libraries

        foreach (Match m in Regex.Matches(File.ReadAllText(index), "\"path\"\\s+\"([^\"]+)\""))
        {
            var path = ProgramFolders.CleanPath(m.Groups[1].Value.Replace(@"\\", @"\"));
            if (path.Length > 0) list.Add(path);
        }
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}

// Decides whether a program that is being uninstalled is really gone.
// Windows' list is not enough: some launchers leave their entry behind.
internal sealed class RemovalCheck
{
    private readonly InstalledProgram _program;
    private readonly string _steamId = "";
    private readonly string _folder = "";
    private int _goneInARow;

    // Must be created BEFORE the uninstaller starts: it remembers what exists now.
    public RemovalCheck(InstalledProgram p, IReadOnlyList<InstalledProgram> installed)
    {
        _program = p;

        var id = SteamLibraries.AppId(p.KeyName, p.UninstallCommand);
        if (id.Length > 0 && SteamLibraries.IsInstalled(id) == true) _steamId = id;

        if (ProgramFolders.LauncherName(p).Length > 0)
        {
            var folder = ProgramFolders.Resolve(p, installed);
            if (folder.IsExclusive && HasFiles(folder.Root)) _folder = folder.Root;
        }
    }

    private DateTime _lastLook = DateTime.MinValue;

    // Called several times a second.
    public bool IsRemoved()
    {
        if (!UninstallRunner.EntryExists(_program)) return true;

        // The slower signs are read once a second: "3 in a row" below counts on that.
        if (DateTime.UtcNow - _lastLook < TimeSpan.FromMilliseconds(900)) return false;
        _lastLook = DateTime.UtcNow;

        var gone = (_steamId.Length > 0 && SteamLibraries.IsInstalled(_steamId) == false)
                   || (_folder.Length > 0 && Directory.Exists(Path.GetPathRoot(_folder)) && !HasFiles(_folder));

        // These signs must hold for a few seconds, to ignore files that are only being moved.
        _goneInARow = gone ? _goneInARow + 1 : 0;
        return _goneInARow >= 3;
    }

    private static bool HasFiles(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return false;
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            return Directory.EnumerateFiles(folder, "*", options).Any();
        }
        catch
        {
            return true; // if unsure, assume it is still there
        }
    }
}
