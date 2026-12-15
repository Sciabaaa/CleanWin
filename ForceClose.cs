using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace CleanUninstaller;

// Every uninstall is "forced": the app's own processes are closed first, so that a running app
// cannot block the uninstaller or leave locked files behind. Only processes whose program file
// is INSIDE the app's own folder are closed, never anything else.
internal static class ForceClose
{
    // Every process running from the app's own folder is closed. Returns how many were closed.
    public static int For(InstalledProgram p, IReadOnlyList<InstalledProgram> all)
    {
        try
        {
            if (p.IsStoreApp) return ForStorePackage(p.PackageFullName);

            var folder = ProgramFolders.Resolve(p, all);
            return folder.IsExclusive ? ForFolder(folder.Root) : 0;
        }
        catch
        {
            return 0; // never stop an uninstall because closing failed
        }
    }

    public static int ForStorePackage(string packageFullName)
    {
        if (string.IsNullOrWhiteSpace(packageFullName)) return 0;
        try
        {
            return CloseWhere(path => path.Contains(@"\WindowsApps\" + packageFullName + @"\", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return 0;
        }
    }

    public static int ForFolder(string root)
    {
        root = root.TrimEnd('\\') + @"\";
        // Never a disk, the Windows folder or a folder with other programs in it.
        if (root.Length < 6) return 0;
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + @"\";
        if (root.StartsWith(windows, StringComparison.OrdinalIgnoreCase)) return 0;
        var files = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).TrimEnd('\\') + @"\";
        var files86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86).TrimEnd('\\') + @"\";
        if (root.Equals(files, StringComparison.OrdinalIgnoreCase) || root.Equals(files86, StringComparison.OrdinalIgnoreCase)) return 0;

        try
        {
            return CloseWhere(path => path.StartsWith(root, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return 0;
        }
    }

    private static int CloseWhere(Func<string, bool> inside)
    {
        var own = Environment.ProcessId;
        var closed = new List<Process>();

        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.Id == own || process.Id <= 4) continue;
                var path = process.MainModule?.FileName;
                if (string.IsNullOrEmpty(path) || !inside(path)) continue;

                // The app's own uninstaller must stay alive.
                var file = Path.GetFileName(path);
                if (file.Contains("unins", StringComparison.OrdinalIgnoreCase)
                    || file.Contains("uninst", StringComparison.OrdinalIgnoreCase)) continue;

                // Only this one: what the app started from elsewhere (a browser, a document) stays open.
                process.Kill();
                closed.Add(process);
            }
            catch
            {
                // protected or already gone
            }
        }

        foreach (var process in closed)
        {
            try { process.WaitForExit(1500); } catch { }
        }
        return closed.Count;
    }
}
