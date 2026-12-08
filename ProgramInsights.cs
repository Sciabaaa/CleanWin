using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CleanUninstaller;

// ---------- Real application icons (read-only) ----------

internal static class IconLoader
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHDefExtractIconW(string file, int index, uint flags,
        out IntPtr large, IntPtr small, uint size);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiGetProductInfoW(string product, string property, StringBuilder value, ref uint length);

    public static ImageSource? Load(InstalledProgram p, ProgramFolder folder)
    {
        if (p.IsStoreApp) return StoreApps.LoadLogo(p.DisplayIcon);

        foreach (var (file, index) in Candidates(p, folder))
        {
            var icon = Extract(file, index);
            if (icon is not null) return icon;
        }
        return null;
    }

    private static IEnumerable<(string File, int Index)> Candidates(InstalledProgram p, ProgramFolder folder)
    {
        // 1. The icon the program registered.
        var registered = ParseIconPath(p.DisplayIcon);
        if (registered.File.Length > 0) yield return registered;

        // 2. The icon of an MSI package.
        var msi = MsiIcon(p.KeyName);
        if (msi.Length > 0) yield return (msi, 0);

        // 3. The main executable in its own folder.
        if (folder.IsExclusive)
        {
            var exe = MainExecutable(folder.Root, p.Name);
            if (exe.Length > 0) yield return (exe, 0);
        }

        // 4. The uninstaller itself (not msiexec, not a launcher).
        var (uninstaller, _) = UninstallRunner.Split(p.UninstallCommand);
        if (ProgramFolders.LauncherName(p).Length == 0 &&
            !uninstaller.Contains("msiexec", StringComparison.OrdinalIgnoreCase))
        {
            var path = ProgramFolders.CleanPath(uninstaller);
            if (path.Length > 0) yield return (path, 0);
        }
    }

    // "C:\App\app.exe,0" -> (C:\App\app.exe, 0)
    internal static (string File, int Index) ParseIconPath(string raw)
    {
        var text = raw.Trim();
        var index = 0;
        var comma = text.LastIndexOf(',');
        if (comma > 0 && int.TryParse(text.AsSpan(comma + 1).Trim(), out var n))
        {
            index = n;
            text = text.Substring(0, comma);
        }
        return (ProgramFolders.CleanPath(text), index);
    }

    private static string MsiIcon(string productCode)
    {
        if (!Guid.TryParse(productCode, out _)) return "";
        try
        {
            var value = new StringBuilder(1024);
            var length = (uint)value.Capacity;
            return MsiGetProductInfoW(productCode, "ProductIcon", value, ref length) == 0
                ? ProgramFolders.CleanPath(value.ToString())
                : "";
        }
        catch
        {
            return "";
        }
    }

    internal static string MainExecutable(string root, string programName)
    {
        try
        {
            var key = ResidueScanner.Normalize(programName);
            var files = new DirectoryInfo(root).EnumerateFiles("*.exe")
                .Where(f => !Regex.IsMatch(f.Name, "unins|setup|crash|report|update|redist", RegexOptions.IgnoreCase))
                .ToList();

            var named = files.FirstOrDefault(f => ResidueScanner.Normalize(Path.GetFileNameWithoutExtension(f.Name)) == key);
            var best = named ?? files.OrderByDescending(f => f.Length).FirstOrDefault();
            return best?.FullName ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static ImageSource? Extract(string file, int index)
    {
        var handle = IntPtr.Zero;
        try
        {
            if (!File.Exists(file)) return null;
            if (SHDefExtractIconW(file, index, 0, out handle, IntPtr.Zero, 128) != 0 || handle == IntPtr.Zero)
                return null;

            var image = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze(); // so the interface thread can use it
            return image;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (handle != IntPtr.Zero) DestroyIcon(handle);
        }
    }
}

// ---------- Size on disk (read-only) ----------

internal static class FolderSize
{
    private static readonly ConcurrentDictionary<string, long> Cache = new(StringComparer.OrdinalIgnoreCase);

    // Size in KB, or 0 if it cannot be measured.
    public static long Measure(string root)
    {
        if (Cache.TryGetValue(root, out var known)) return known;
        try
        {
            if (!Directory.Exists(root)) return 0;
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
            };
            long bytes = 0;
            foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", options)) bytes += file.Length;
            return Cache[root] = bytes / 1024;
        }
        catch
        {
            return 0;
        }
    }
}
