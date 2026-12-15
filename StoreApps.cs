using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace CleanUninstaller;

// Apps from the Microsoft Store (and other packaged apps) of the current user.
// Windows' own PowerShell commands list and remove them.
internal static partial class StoreApps
{
    public const string Source = "Microsoft Store app";

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string source, StringBuilder output, int size, IntPtr reserved);

    private sealed class Package
    {
        public string? Name { get; set; }
        public string? FullName { get; set; }
        public string? Family { get; set; }
        public string? Version { get; set; }
        public string? Location { get; set; }
        public bool IsSystem { get; set; }        // only filled for debloating
        public string? Provisioned { get; set; }  // only filled for debloating
    }

    // Left out on purpose: frameworks, resource packs, Windows' own system apps
    // and everything Windows does not allow to remove.
    private const string ListScript =
        "$r = @(Get-AppxPackage | Where-Object { -not $_.IsFramework -and -not $_.IsResourcePackage "
        + "-and -not $_.NonRemovable -and \"$($_.SignatureKind)\" -ne 'System' } | ForEach-Object { "
        + "[pscustomobject]@{ Name = $_.Name; FullName = $_.PackageFullName; Family = $_.PackageFamilyName; "
        + "Version = \"$($_.Version)\"; Location = $_.InstallLocation } }); ConvertTo-Json -InputObject $r -Compress";

    // READ-ONLY.
    public static List<InstalledProgram> Scan()
    {
        var (code, output, error) = PowerShell(ListScript);
        if (code != 0) throw new IOException("Windows could not list the Store apps. " + FirstLine(error));

        var packages = ReadList(output);
        var apps = new List<InstalledProgram>();
        foreach (var package in packages)
        {
            if (string.IsNullOrEmpty(package.Name) || string.IsNullOrEmpty(package.FullName)) continue;
            apps.Add(Describe(package));
        }
        return apps;
    }

    private static List<Package> ReadList(string output)
    {
        try
        {
            if (JsonSerializer.Deserialize<List<Package>>(output.Trim('\uFEFF', ' ', '\r', '\n')) is { } list) return list;
        }
        catch (JsonException)
        {
            // Said below.
        }
        throw new IOException("Windows did not return the list of apps. Restart the PC and try again.");
    }

    private static InstalledProgram Describe(Package package)
    {
        var name = "";
        var publisher = "";
        var logo = "";
        var location = package.Location ?? "";

        try
        {
            var manifest = XDocument.Load(Path.Combine(location, "AppxManifest.xml"));
            var properties = manifest.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "Properties");

            string Read(string element) =>
                properties?.Elements().FirstOrDefault(e => e.Name.LocalName == element)?.Value.Trim() ?? "";

            name = Resolve(Read("DisplayName"), package);
            publisher = Resolve(Read("PublisherDisplayName"), package);
            logo = FindLogo(location, Read("Logo"));
        }
        catch
        {
            // Without a readable manifest the package name is shown.
        }

        return new InstalledProgram
        {
            Name = name.Length > 0 ? name : package.Name!,
            Version = package.Version ?? "",
            Publisher = publisher,
            InstallLocation = location,
            DisplayIcon = logo,
            Source = Source,
            KeyName = package.FullName!,
            PackageFullName = package.FullName!,
            PackageFamilyName = package.Family ?? "",
        };
    }

    // Names are often only a reference ("ms-resource:AppName") that Windows has to translate.
    private static string Resolve(string value, Package package)
    {
        if (!value.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) return value;

        var key = value.Substring("ms-resource:".Length);
        var candidates = new List<string>();
        if (key.StartsWith("//", StringComparison.Ordinal))
        {
            candidates.Add(value);
        }
        else
        {
            key = key.TrimStart('/');
            var root = "ms-resource://" + package.Name + "/";
            if (key.Contains('/')) candidates.Add(root + key);
            candidates.Add(root + "Resources/" + key);
        }

        foreach (var candidate in candidates)
        {
            var text = new StringBuilder(1024);
            if (SHLoadIndirectString("@{" + package.FullName + "?" + candidate + "}", text, text.Capacity,
                    IntPtr.Zero) == 0)
                return text.ToString().Trim();
        }
        return "";
    }

    // The manifest names "Assets\Logo.png"; the files are often "Assets\Logo.scale-200.png".
    private static string FindLogo(string folder, string relative)
    {
        if (relative.Length == 0) return "";

        var exact = Path.Combine(folder, relative);
        if (File.Exists(exact)) return exact;

        var directory = Path.GetDirectoryName(exact);
        if (directory is null || !Directory.Exists(directory)) return "";

        return Directory.EnumerateFiles(directory,
                Path.GetFileNameWithoutExtension(exact) + ".*" + Path.GetExtension(exact))
            .Where(f => !f.Contains("contrast", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => new FileInfo(f).Length)
            .FirstOrDefault() ?? "";
    }

    public static ImageSource? LoadLogo(string file)
    {
        if (file.Length == 0 || !File.Exists(file)) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad; // the file is not kept open
            image.UriSource = new Uri(file);
            image.EndInit();
            image.Freeze();
            return IsVisibleOnWhite(image) ? image : null;
        }
        catch
        {
            return null;
        }
    }

    // False for logos that are empty or almost entirely white.
    private static bool IsVisibleOnWhite(BitmapSource image)
    {
        var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var stride = bgra.PixelWidth * 4;
        var pixels = new byte[stride * bgra.PixelHeight];
        bgra.CopyPixels(pixels, stride, 0);

        int drawn = 0, dark = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 60) continue; // transparent
            drawn++;
            if (0.114 * pixels[i] + 0.587 * pixels[i + 1] + 0.299 * pixels[i + 2] < 215) dark++;
        }
        return drawn > 0 && dark > drawn / 10;
    }

    // Returns "" when the app is gone, otherwise the reason why it is still there.
    public static string Remove(InstalledProgram p)
    {
        ForceClose.ForStorePackage(p.PackageFullName);
        var name = p.PackageFullName.Replace("'", "''");
        var (code, _, error) = PowerShell("Remove-AppxPackage -Package '" + name + "'");
        if (code != 0) return "Windows could not remove this app. " + FirstLine(error);

        return Scan().Any(a => a.PackageFullName == p.PackageFullName)
            ? "Windows reports no error, but the app is still installed."
            : "";
    }

    private static string FirstLine(string text) =>
        text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";

    private static (int Code, string Output, string Error) PowerShell(string command)
    {
        // Errors are written as plain text, so they can be shown to the person.
        var script = "$ProgressPreference = 'SilentlyContinue'; [Console]::OutputEncoding = [Text.Encoding]::UTF8; "
                     + "try { $ErrorActionPreference = 'Stop'; " + command
                     + " } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }";

        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-EncodedCommand",
                     Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new IOException("PowerShell could not start");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(300000))
        {
            process.Kill();
            throw new IOException("Windows did not answer");
        }
        return (process.ExitCode, output.Result, errors.Result);
    }
}

// READ-ONLY. What may remain after Windows has removed a Store app.
public static partial class ResidueScanner
{
    public static List<Residue> ScanStoreApp(InstalledProgram p, IReadOnlyList<InstalledProgram> installed)
    {
        var c = new Collector();

        // The app's own data folders carry its unique package name.
        if (p.PackageFamilyName.Length > 0)
        {
            foreach (var root in new[]
                     {
                         Folder(Environment.SpecialFolder.LocalApplicationData),
                         Folder(Environment.SpecialFolder.CommonApplicationData),
                     })
            {
                var data = Join(root, "Packages", p.PackageFamilyName);
                if (data.Length > 0 && Directory.Exists(data))
                    c.Add(ResidueKind.Folder, data, "Data folder of this Store app", 1, personal: true);
            }
        }

        // Microsoft's app names are everyday words (Photos, Camera, Maps): names would prove nothing.
        if (!p.Publisher.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase))
        {
            var noFolder = new ProgramFolder("", false, false, new List<string>());
            var keys = NameKeys(p, noFolder, installed);
            if (keys.Count > 0)
                ScanNamedLocations(keys, Normalize(p.Publisher), ProgramFolders.OtherFolders(p, installed), c);
        }

        return c.ToSortedList();
    }
}
