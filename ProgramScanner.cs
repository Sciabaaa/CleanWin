using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Windows.Media;
using Microsoft.Win32;

namespace CleanUninstaller;

public sealed class InstalledProgram : INotifyPropertyChanged
{
    public string Name { get; init; } = "";
    public string Version { get; init; } = "";
    public string Publisher { get; init; } = "";
    public string DisplayIcon { get; init; } = "";
    public string InstallLocation { get; init; } = "";
    public string UninstallCommand { get; init; } = "";
    public string QuietCommand { get; init; } = ""; // the app's own "no questions" command, if any
    public string Source { get; init; } = "";

    // Where the program is registered (needed to know when its uninstaller has finished).
    public RegistryHive Hive { get; init; }
    public RegistryView View { get; init; }
    public string KeyName { get; init; } = "";

    // Protection: drivers, runtimes and locked components are locked in Guided mode (see ProtectionPolicy).
    public bool NoRemove { get; init; }
    public string ProtectionKind { get; init; } = "";
    public string ProtectionReason { get; init; } = "";
    public bool IsProtected => ProtectionKind.Length > 0;

    public string Id => Hive + "|" + View + "|" + KeyName;

    public string RegistryPath =>
        (Hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM") + @"\"
        + (View == RegistryView.Registry32 ? @"SOFTWARE\WOW6432Node" + ProgramScanner.UninstallPath.Substring("SOFTWARE".Length)
                                           : ProgramScanner.UninstallPath)
        + @"\" + KeyName;

    // Broken programs cannot be removed the normal way (see BrokenPrograms.cs).
    public ProgramHealth Health { get; init; }
    public bool IsBroken => Health != ProgramHealth.Working;
    // Only these can be cleaned up: an offline program may be perfectly fine.
    public bool CanCleanUp => Health is ProgramHealth.Broken or ProgramHealth.Orphaned;

    // Store apps are packages: they have no uninstaller and no entry in the registry list.
    public string PackageFullName { get; init; } = "";
    public string PackageFamilyName { get; init; } = "";
    public bool IsStoreApp => PackageFullName.Length > 0;

    public string StatusText => IsProtected ? ProtectionKind : IsBroken ? Health.ToString() : IsStoreApp ? "Store" : "";
    public string StatusGlyph => IsLocked ? "\uE72E" : IsBroken ? "\uE7BA" : "";

    // Protected programs are locked in Guided mode only. Expert mode just labels them.
    private bool _expertView;
    public bool ExpertView { get => _expertView; set { _expertView = value; Changed(); } }
    public bool IsLocked => IsProtected && !ExpertView;

    // ----- Values that may arrive a little later (icons, measured size) -----

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

    private long _sizeKb;
    public long SizeKb { get => _sizeKb; set { _sizeKb = value; Changed(); } }
    public string SizeText => ProgramScanner.FormatSize(SizeKb);

    private string _installDate = "";
    public string InstallDate { get => _installDate; set { _installDate = value; Changed(); } }

    private ImageSource? _icon;
    public ImageSource? Icon { get => _icon; set { _icon = value; Changed(); } }

    // ----- Updates, known once winget has answered -----

    private string _updateId = "", _update = "";
    public string UpdateId => _updateId;
    public bool HasUpdate => _update.Length > 0;
    public string UpdateText => HasUpdate ? "Update to " + _update : "";
    public void SetUpdate(string wingetId, string version)
    {
        if (wingetId == _updateId && version == _update) return;
        _updateId = wingetId;
        _update = version;
        Changed();
    }

    // Only used by the interface.
    public string Initial => Name.Length > 0 ? char.ToUpperInvariant(Name[0]).ToString() : "?";
    public string BadgeColor => Palette.BadgeFor(Name);
}

// READ-ONLY. This class only reads the registry and never changes anything.
public static class ProgramScanner
{
    internal const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public static List<InstalledProgram> Scan()
    {
        var sources = new (RegistryHive Hive, RegistryView View, string Label)[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64, "All users (64-bit)"),
            (RegistryHive.LocalMachine, RegistryView.Registry32, "All users (32-bit)"),
            (RegistryHive.CurrentUser, RegistryView.Registry64, "Current user"),
        };

        var results = new List<InstalledProgram>();
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var (hive, view, label) in sources)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = baseKey.OpenSubKey(UninstallPath);
                if (uninstall is null) continue;

                foreach (var subName in uninstall.GetSubKeyNames())
                {
                    try
                    {
                        // This app's own entry (see installer.iss): it cannot remove itself while running.
                        if (subName.Equals("{7B2E6C41-3D9A-4F57-9C2B-5A1E8D0F4B93}_is1", StringComparison.OrdinalIgnoreCase))
                            continue;

                        using var key = uninstall.OpenSubKey(subName);
                        if (key is null) continue;

                        var name = (key.GetValue("DisplayName") as string)?.Trim();
                        if (string.IsNullOrEmpty(name)) continue;

                        // Skip hidden system components and updates/hotfixes.
                        if (key.GetValue("SystemComponent") is int sc && sc == 1) continue;
                        if (!string.IsNullOrEmpty(key.GetValue("ParentKeyName") as string)) continue;
                        var releaseType = key.GetValue("ReleaseType") as string ?? "";
                        if (releaseType is "Update" or "Security Update" or "Hotfix" or "Service Pack") continue;

                        var version = (key.GetValue("DisplayVersion") as string)?.Trim() ?? "";

                        // A Steam game that Steam no longer has is only a forgotten entry.
                        var command = (key.GetValue("UninstallString") as string)?.Trim() ?? "";
                        var steamId = SteamLibraries.AppId(subName, command);
                        if (steamId.Length > 0 && SteamLibraries.IsInstalled(steamId) == false) continue;

                        long sizeKb = 0;
                        if (key.GetValue("EstimatedSize") is int size && size > 0) sizeKb = size;

                        var installLocation = (key.GetValue("InstallLocation") as string)?.Trim() ?? "";
                        var uninstallCommand = command;
                        // A Windows Installer package can always be removed through its code.
                        if (uninstallCommand.Length == 0 && Guid.TryParse(subName, out _)
                            && key.GetValue("WindowsInstaller") is int wi && wi == 1)
                            uninstallCommand = "MsiExec.exe /X" + subName;
                        var displayIcon = (key.GetValue("DisplayIcon") as string)?.Trim() ?? "";
                        var noRemove = key.GetValue("NoRemove") is int nr && nr == 1;
                        var protection = ProtectionPolicy.Classify(name, installLocation, uninstallCommand, noRemove);

                        var program = new InstalledProgram
                        {
                            Name = name,
                            Version = version,
                            Publisher = (key.GetValue("Publisher") as string)?.Trim() ?? "",
                            InstallDate = FormatDate(key.GetValue("InstallDate") as string),
                            SizeKb = sizeKb,
                            DisplayIcon = displayIcon,
                            Health = protection.Kind.Length == 0
                                ? ProgramHealthCheck.Examine(uninstallCommand, installLocation, displayIcon)
                                : ProgramHealth.Working,
                            InstallLocation = installLocation,
                            UninstallCommand = uninstallCommand,
                            QuietCommand = (key.GetValue("QuietUninstallString") as string)?.Trim() ?? "",
                            Source = label,
                            Hive = hive,
                            View = view,
                            KeyName = subName,
                            NoRemove = noRemove,
                            ProtectionKind = protection.Kind,
                            ProtectionReason = protection.Reason,
                        };

                        // Same program can appear in more than one place: show it once,
                        // and never let a broken copy hide a working one.
                        var identity = name + "|" + version;
                        if (!seen.TryGetValue(identity, out var index))
                        {
                            seen[identity] = results.Count;
                            results.Add(program);
                        }
                        else if (results[index].IsBroken && !program.IsBroken)
                        {
                            results[index] = program;
                        }
                    }
                    catch
                    {
                        // One unreadable entry must not stop the whole scan.
                    }
                }
            }
            catch
            {
                // Same for a whole registry location.
            }
        }

        return results
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string FormatDate(string? raw)
    {
        if (raw is not null &&
            DateTime.TryParseExact(raw, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
        {
            return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        return "";
    }

    internal static string FormatSize(long kb)
    {
        if (kb <= 0) return "";
        double mb = kb / 1024.0;
        if (mb < 1) return "< 1 MB";
        return mb >= 1024
            ? (mb / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " GB"
            : mb.ToString("0", CultureInfo.InvariantCulture) + " MB";
    }
}
