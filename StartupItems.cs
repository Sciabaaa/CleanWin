using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace CleanUninstaller;

// One line of the Startup page: an app that starts with Windows, or a service.
public sealed class StartupRow : INotifyPropertyChanged
{
    public bool IsService { get; init; }
    public string Name { get; init; } = "";
    public string Summary { get; init; } = "";    // what it does, or where it is
    public string Glyph { get; init; } = "";
    public ImageSource? Icon { get; init; }
    public int Risk { get; init; } = 2;            // 1 = Safe, 2 = Check, 3 = Careful
    public string Reason { get; init; } = "";
    public bool IsLocked { get; init; }
    public string LockReason { get; init; } = "";
    public string SourceText { get; init; } = "";

    // Apps: the Windows list that remembers which entries are switched off.
    internal RegistryHive ApprovedHive { get; init; }
    internal string ApprovedPath { get; init; } = "";
    internal string ValueName { get; init; } = "";
    // Services:
    internal string ServiceName { get; init; } = "";

    private bool _enabled;
    public bool Enabled { get => _enabled; set { _enabled = value; Changed(); } }

    private string _startText = "";
    public string StartText { get => _startText; set { _startText = value; Changed(); } }

    public bool CanChange => !IsLocked;
    public string RightText => (IsService ? StartText : SourceText) + (IsLocked ? " · Locked" : "");
    public string ToolTipText => IsLocked ? LockReason : Reason;
    public string RiskText => Risk + " · " + (Risk switch { 1 => "Safe", 2 => "Check", _ => "Careful" });
    public string RiskColor => Risk switch { 1 => Palette.Green, 2 => Palette.Yellow, _ => Palette.Red };
    public string RiskBackground => Risk switch { 1 => Palette.GreenSoft, 2 => Palette.OrangeSoft, _ => Palette.RedSoft };

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}

// The risk and the description of the services, written by hand.
// A Windows service that is not listed is "Careful"; a third-party service that is not listed is "Check".
internal static class StartupCatalog
{
    public static readonly Dictionary<string, (int Risk, string Text)> Services =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // 1 · Safe: optional, Windows works without them at startup.
            ["DiagTrack"] = (1, "Sends diagnostic and usage data to Microsoft."),
            ["dmwappushservice"] = (1, "Routes push messages used by telemetry and device management."),
            ["MapsBroker"] = (1, "Downloads offline maps for the Maps app."),
            ["Fax"] = (1, "Sends and receives faxes."),
            ["RetailDemo"] = (1, "Runs the Windows retail demo mode."),
            ["WMPNetworkSvc"] = (1, "Shares Windows Media Player libraries with other devices."),
            ["WerSvc"] = (1, "Sends error reports to Microsoft when something crashes."),
            ["RemoteRegistry"] = (1, "Lets other computers edit the registry of this PC."),
            ["SharedAccess"] = (1, "Internet Connection Sharing: shares this PC's connection with other devices."),
            ["icssvc"] = (1, "Mobile Hotspot: shares the connection over Wi-Fi."),
            ["PhoneSvc"] = (1, "Manages the phone state of the device."),
            ["SCardSvr"] = (1, "Reads smart cards."),
            ["ScDeviceEnum"] = (1, "Finds smart card readers."),
            ["SCPolicySvc"] = (1, "Locks the PC when a smart card is removed."),
            ["lfsvc"] = (1, "Geolocation: tells apps where this PC is."),
            ["WalletService"] = (1, "Supports wallet and payment apps."),
            ["workfolderssvc"] = (1, "Work Folders: syncs files from a work server."),
            ["AJRouter"] = (1, "Routes messages for AllJoyn smart devices."),
            ["edgeupdate"] = (1, "Keeps Microsoft Edge up to date."),
            ["edgeupdatem"] = (1, "Keeps Microsoft Edge up to date."),
            ["MicrosoftEdgeElevationService"] = (1, "Lets Microsoft Edge update itself with the needed permissions."),
            ["gupdate"] = (1, "Keeps Google apps up to date."),
            ["gupdatem"] = (1, "Keeps Google apps up to date."),
            ["GoogleChromeElevationService"] = (1, "Lets Google Chrome update itself with the needed permissions."),
            ["Steam Client Service"] = (1, "Installs and repairs Steam components and games."),
            ["AdobeARMservice"] = (1, "Keeps Adobe Acrobat and Reader up to date."),
            ["AGMService"] = (1, "Adobe Genuine Monitor: checks that Adobe software is genuine."),
            ["AGSService"] = (1, "Adobe Genuine Software Integrity: checks that Adobe software is genuine."),

            // 2 · Check: a feature or an app may stop working.
            ["XblAuthManager"] = (2, "Xbox Live Auth Manager: signs in to Xbox services."),
            ["XblGameSave"] = (2, "Xbox Live Game Save: syncs game saves to the cloud."),
            ["XboxGipSvc"] = (2, "Xbox Accessory Management: manages Xbox controllers."),
            ["XboxNetApiSvc"] = (2, "Xbox Live Networking: supports Xbox multiplayer features."),
            ["Spooler"] = (2, "Print Spooler: sends documents to printers."),
            ["PrintNotify"] = (2, "Printer notifications and extensions."),
            ["bthserv"] = (2, "Bluetooth Support: finds and connects Bluetooth devices."),
            ["BTAGService"] = (2, "Bluetooth Audio Gateway: sound for Bluetooth headsets."),
            ["BthAvctpSvc"] = (2, "Bluetooth audio and video controls."),
            ["SysMain"] = (2, "SysMain (Superfetch): preloads often used apps so they open faster."),
            ["WSearch"] = (2, "Windows Search: indexes files so that searches are quick."),
            ["BITS"] = (2, "Downloads files in the background (used by Windows Update and some apps)."),
            ["TermService"] = (2, "Remote Desktop: lets other PCs connect to this one."),
            ["SessionEnv"] = (2, "Remote Desktop Configuration."),
            ["UmRdpService"] = (2, "Remote Desktop port redirector."),
            ["PcaSvc"] = (2, "Program Compatibility Assistant: helps old programs run."),
            ["TabletInputService"] = (2, "Touch keyboard and handwriting panel."),
            ["StiSvc"] = (2, "Windows Image Acquisition: scanners and cameras."),
            ["WbioSrvc"] = (2, "Biometric Service: fingerprint and face sign-in."),
            ["Netlogon"] = (2, "Signs in to a work or school domain."),
            ["LanmanServer"] = (2, "Server: shares files and printers with other PCs."),
            ["Themes"] = (2, "Themes: the visual styles of Windows."),
            ["WpnService"] = (2, "Push Notifications: notifications from apps."),
            ["ShellHWDetection"] = (2, "Shell Hardware Detection: AutoPlay when a device is connected."),
            ["FontCache"] = (2, "Windows Font Cache: keeps fonts ready for apps."),
            ["InstallService"] = (2, "Microsoft Store Install Service: installs Store apps."),
            ["ClipSVC"] = (2, "Client License Service: licenses of Store apps."),
            ["AppXSvc"] = (2, "AppX Deployment: installs and updates Store apps."),
            ["CDPSvc"] = (2, "Connected Devices Platform: syncs with nearby devices."),
            ["wlidsvc"] = (2, "Microsoft Account Sign-in Assistant."),

            // 3 · Careful: Windows, your security or your network depend on them.
            ["wuauserv"] = (3, "Windows Update: downloads and installs updates."),
            ["UsoSvc"] = (3, "Update Orchestrator: schedules the Windows updates."),
            ["WaaSMedicSvc"] = (3, "Windows Update Medic: repairs Windows Update."),
            ["WinDefend"] = (3, "Microsoft Defender Antivirus: protects against malware."),
            ["WdNisSvc"] = (3, "Microsoft Defender Network Inspection: blocks network attacks."),
            ["Sense"] = (3, "Microsoft Defender for Endpoint: advanced threat protection."),
            ["SecurityHealthService"] = (3, "Windows Security: shows the protection status of this PC."),
            ["wscsvc"] = (3, "Security Center: monitors the protection settings."),
            ["mpssvc"] = (3, "Windows Defender Firewall: blocks unwanted network traffic."),
            ["BFE"] = (3, "Base Filtering Engine: manages the firewall and network rules."),
            ["Audiosrv"] = (3, "Windows Audio: sound for apps and games."),
            ["AudioEndpointBuilder"] = (3, "Audio Endpoint Builder: manages the sound devices."),
            ["WlanSvc"] = (3, "WLAN AutoConfig: connects to Wi-Fi."),
            ["Dhcp"] = (3, "DHCP Client: gets the network address of this PC."),
            ["Dnscache"] = (3, "DNS Client: finds the address of websites."),
            ["NlaSvc"] = (3, "Network Location Awareness: knows which network is connected."),
            ["netprofm"] = (3, "Network List: tracks the networks this PC knows."),
            ["nsi"] = (3, "Network Store Interface: gives network information to apps."),
            ["EventLog"] = (3, "Windows Event Log: records what happens on this PC."),
            ["EventSystem"] = (3, "COM+ Event System: sends events between Windows parts."),
            ["CryptSvc"] = (3, "Cryptographic Services: certificates and signature checks."),
            ["TrustedInstaller"] = (3, "Windows Modules Installer: installs updates and Windows features."),
            ["VaultSvc"] = (3, "Credential Manager: stores passwords and sign-ins."),
            ["Power"] = (3, "Power: manages the power settings."),
            ["PlugPlay"] = (3, "Plug and Play: detects new hardware."),
            ["LanmanWorkstation"] = (3, "Workstation: connects to shared folders on other PCs."),
            ["Winmgmt"] = (3, "Windows Management Instrumentation: information used by many tools."),
            ["Schedule"] = (3, "Task Scheduler: runs the scheduled tasks of Windows and apps."),
        };

    // Windows needs these to start: they cannot be changed here, not even in Expert mode.
    public static readonly HashSet<string> NeverTouch = new(StringComparer.OrdinalIgnoreCase)
    {
        "RpcSs", "RpcEptMapper", "DcomLaunch", "LSM", "SamSs", "BrokerInfrastructure", "CoreMessagingRegistrar",
        "SystemEventsBroker", "TimeBrokerSvc", "ProfSvc", "gpsvc", "StateRepository", "UserManager", "Winmgmt",
        "Schedule", "PlugPlay", "Power", "EventLog", "CryptSvc", "nsi", "Dhcp", "Dnscache", "TrustedInstaller",
        "WaaSMedicSvc", "BFE", "mpssvc", "WinDefend", "SecurityHealthService",
    };

    private static readonly Regex Security = new(
        @"antivirus|anti-virus|kaspersky|norton|mcafee|avast|\bavg\b|bitdefender|\beset\b|malwarebytes|sophos|webroot|trend micro|f-secure|windows defender|security ?health",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex Hardware = new(
        @"nvidia|nvdisplay|nvcontainer|realtek|rtkaud|intel\(|intel |amd |radeon|logitech|corsair|razer|steelseries|armoury|nahimic|synaptics|wacom|elgato|killer",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex AntiCheat = new(
        @"easyanticheat|battleye|\bvgc\b|\bvgk\b|faceit|xigncode|ricochet",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex Updater = new(@"update|updater", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string Why(int risk) => risk switch
    {
        1 => "Optional: turning it off will not break Windows.",
        2 => "Some features or apps may stop working without it.",
        _ => "Windows, your security or your network may depend on it.",
    };

    public static (int Risk, string Reason) ClassifyApp(string name, string command, string publisher)
    {
        var text = name + " " + command + " " + publisher;
        if (Security.IsMatch(text))
            return (3, "Security software: if it does not start, this PC may be left unprotected.");
        if (Hardware.IsMatch(text))
            return (2, "Hardware or driver helper: some features of your devices may stop working.");
        if (publisher.Contains("Microsoft", StringComparison.OrdinalIgnoreCase))
            return (2, "Made by Microsoft: it may be part of Windows or Office.");
        return (1, "Safe to turn off: you can still open it by hand.");
    }

    public static (int Risk, string Reason) ClassifyService(string name, string display, string exe, bool windows)
    {
        if (Services.TryGetValue(name, out var known)) return (known.Risk, Why(known.Risk));
        if (windows) return (3, Why(3)); // a Windows service that is not in the list
        var text = name + " " + display + " " + exe;
        if (Security.IsMatch(text)) return (3, "Security software: if it does not start, this PC may be left unprotected.");
        if (AntiCheat.IsMatch(text)) return (2, "Needed by some online games.");
        if (Hardware.IsMatch(text)) return (2, "Hardware or driver service: some features of your devices may stop working.");
        if (Updater.IsMatch(name + " " + display)) return (1, "Only keeps an app up to date: the app can still update itself when you open it.");
        return (2, "Third-party service: its app may stop working properly if it does not start with Windows.");
    }
}

// Shared small helpers.
internal static class StartupHelpers
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHLoadIndirectString(string source, StringBuilder buffer, int size, IntPtr reserved);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfoW(string path, uint attributes, ref ShFileInfo info, uint size, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    // Windows texts are often a reference like "@%SystemRoot%\system32\x.dll,-100".
    public static string Resolve(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        if (!text.StartsWith('@')) return text.Trim();
        try
        {
            var buffer = new StringBuilder(512);
            return SHLoadIndirectString(text, buffer, buffer.Capacity, IntPtr.Zero) == 0 ? buffer.ToString().Trim() : "";
        }
        catch
        {
            return "";
        }
    }

    // First sentence, at most 150 characters.
    public static string Shorten(string text)
    {
        text = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        var end = text.IndexOf(". ", StringComparison.Ordinal);
        if (end > 0) text = text.Substring(0, end + 1);
        return text.Length > 150 ? text.Substring(0, 147).TrimEnd() + "..." : text;
    }

    // The program inside a command line: "C:\App\a.exe" -x  ->  C:\App\a.exe
    public static string ExeOf(string command)
    {
        var text = Environment.ExpandEnvironmentVariables(command.Trim());
        if (text.StartsWith("\\SystemRoot\\", StringComparison.OrdinalIgnoreCase))
            text = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + text.Substring("\\SystemRoot".Length);
        if (text.StartsWith('"'))
        {
            var end = text.IndexOf('"', 1);
            return end > 0 ? text.Substring(1, end - 1) : text.Trim('"');
        }
        var exe = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? text.Substring(0, exe + 4) : text;
    }

    public static ImageSource? IconOf(string path)
    {
        try
        {
            if (path.Length == 0 || !File.Exists(path)) return null;
            var info = new ShFileInfo();
            var result = SHGetFileInfoW(path, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), 0x100); // SHGFI_ICON
            if (result == IntPtr.Zero || info.Icon == IntPtr.Zero) return null;
            try
            {
                var source = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            finally
            {
                DestroyIcon(info.Icon);
            }
        }
        catch
        {
            return null;
        }
    }
}

// Apps that start with Windows. Switching one off uses the same list as Task Manager (StartupApproved):
// nothing is deleted, so it can be switched on again at any time.
internal static class StartupApps
{
    private const string ApprovedRoot = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public static List<StartupRow> Read(bool expert)
    {
        var rows = new List<StartupRow>();
        AddRegistry(rows, RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "Run",
                    "Registry · current user", expert);
        AddRegistry(rows, RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Run",
                    "Registry · all users", expert);
        AddRegistry(rows, RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32",
                    "Registry · all users, 32-bit", expert);
        AddFolder(rows, Environment.GetFolderPath(Environment.SpecialFolder.Startup), RegistryHive.CurrentUser,
                  "Startup folder · current user", expert);
        AddFolder(rows, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), RegistryHive.LocalMachine,
                  "Startup folder · all users", expert);
        return rows.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void AddRegistry(List<StartupRow> rows, RegistryHive hive, string path, string approved,
                                    string source, bool expert)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = root.OpenSubKey(path);
            if (key is null) return;

            foreach (var valueName in key.GetValueNames())
            {
                if (valueName.Length == 0) continue;
                var command = (key.GetValue(valueName) as string ?? "").Trim();
                if (command.Length == 0) continue;
                rows.Add(Make(valueName, command, command, hive, ApprovedRoot + approved, valueName, source, expert));
            }
        }
        catch
        {
            // a list that cannot be read is left out
        }
    }

    private static void AddFolder(List<StartupRow> rows, string folder, RegistryHive hive, string source, bool expert)
    {
        try
        {
            if (folder.Length == 0 || !Directory.Exists(folder)) return;
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var fileName = Path.GetFileName(file);
                if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                rows.Add(Make(Path.GetFileNameWithoutExtension(file), file, file, hive,
                              ApprovedRoot + "StartupFolder", fileName, source, expert));
            }
        }
        catch
        {
            // a folder that cannot be read is left out
        }
    }

    private static StartupRow Make(string fallbackName, string command, string iconSource, RegistryHive hive,
                                   string approvedPath, string valueName, string source, bool expert)
    {
        var exe = iconSource == command && !File.Exists(command) ? StartupHelpers.ExeOf(command) : command;
        var publisher = "";
        var description = "";
        try
        {
            if (File.Exists(exe) && !exe.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                var info = FileVersionInfo.GetVersionInfo(exe);
                publisher = info.CompanyName?.Trim() ?? "";
                description = info.FileDescription?.Trim() ?? "";
            }
        }
        catch
        {
            // no version information
        }

        var name = description.Length > 0 ? description : fallbackName;
        var (risk, reason) = StartupCatalog.ClassifyApp(name + " " + fallbackName, command, publisher);
        var locked = risk == 3 && !expert;
        return new StartupRow
        {
            Name = name,
            Summary = (publisher.Length > 0 ? publisher + " · " : "") + command,
            Glyph = "\uE71D",
            Icon = StartupHelpers.IconOf(exe),
            Risk = risk,
            Reason = reason,
            IsLocked = locked,
            LockReason = "Locked in Guided mode. Switch to Expert in Settings to change it.",
            SourceText = source,
            ApprovedHive = hive,
            ApprovedPath = approvedPath,
            ValueName = valueName,
            Enabled = IsEnabled(hive, approvedPath, valueName),
        };
    }

    // 02 / 06 = on, 03 / 07 = off (the odd ones are off). No value = on.
    private static bool IsEnabled(RegistryHive hive, string approvedPath, string valueName)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = root.OpenSubKey(approvedPath);
            return key?.GetValue(valueName) is not byte[] { Length: > 0 } data || (data[0] & 1) == 0;
        }
        catch
        {
            return true;
        }
    }

    // "" when it worked, otherwise what went wrong.
    public static string Set(StartupRow row, bool enable)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(row.ApprovedHive, RegistryView.Registry64);
            using var key = root.CreateSubKey(row.ApprovedPath, writable: true);
            var data = new byte[12];
            if (enable)
            {
                data[0] = 2;
            }
            else
            {
                data[0] = 3;
                BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(data, 4);
            }
            key.SetValue(row.ValueName, data, RegistryValueKind.Binary);
            return IsEnabled(row.ApprovedHive, row.ApprovedPath, row.ValueName) == enable
                ? "" : "Windows did not keep the change.";
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }
}

// Services. Switching one off sets it to Manual (it no longer starts with Windows, but Windows or an app can
// still start it when needed). What it was before is remembered, so that switching it on restores it.
internal static class StartupServices
{
    private static string OriginalsFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CleanUninstaller", "startup-original.json");

    public static List<StartupRow> Read(bool expert)
    {
        var rows = new List<StartupRow>();
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        using var services = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
        if (services is null) return rows;

        foreach (var name in services.GetSubKeyNames())
        {
            try
            {
                using var key = services.OpenSubKey(name);
                if (key is null) continue;
                if (key.GetValue("Type") is not int type) continue;
                if ((type & 0x30) == 0) continue; // drivers
                if ((type & 0xC0) != 0) continue; // per-user services: Windows creates them at every sign-in
                if (key.GetValue("Start") is not int start || start < 2 || start > 4) continue;

                var display = StartupHelpers.Resolve(key.GetValue("DisplayName") as string);
                if (display.Length == 0) display = name;
                var exe = StartupHelpers.ExeOf(key.GetValue("ImagePath") as string ?? "");
                var isWindows = exe.StartsWith(windows, StringComparison.OrdinalIgnoreCase)
                                || exe.Contains(@"\Windows Defender\", StringComparison.OrdinalIgnoreCase);

                var (risk, reason) = StartupCatalog.ClassifyService(name, display, exe, isWindows);
                string summary;
                if (StartupCatalog.Services.TryGetValue(name, out var known)) summary = known.Text;
                else
                {
                    summary = StartupHelpers.Shorten(StartupHelpers.Resolve(key.GetValue("Description") as string));
                    if (summary.Length == 0) summary = "No description available.";
                }

                var never = StartupCatalog.NeverTouch.Contains(name);
                rows.Add(new StartupRow
                {
                    IsService = true,
                    Name = display,
                    Summary = summary,
                    Glyph = "\uE713",
                    Risk = risk,
                    Reason = reason,
                    IsLocked = never || (risk == 3 && !expert),
                    LockReason = never ? "Windows needs this service to start: it cannot be changed here."
                                       : "Locked in Guided mode. Switch to Expert in Settings to change it.",
                    ServiceName = name,
                    Enabled = start == 2,
                    StartText = StartText(start, key.GetValue("DelayedAutostart") as int? == 1),
                });
            }
            catch
            {
                // a service that cannot be read is left out
            }
        }
        return rows.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string StartText(int start, bool delayed) => start switch
    {
        2 => delayed ? "Automatic (delayed)" : "Automatic",
        3 => "Manual",
        4 => "Disabled",
        _ => "Unknown",
    };

    // What the service is set to now: auto, delayed-auto, demand or disabled.
    private static string Kind(string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name);
        var start = key?.GetValue("Start") as int? ?? 3;
        var delayed = key?.GetValue("DelayedAutostart") as int? == 1;
        return start switch { 2 => delayed ? "delayed-auto" : "auto", 4 => "disabled", _ => "demand" };
    }

    private static Dictionary<string, string> LoadOriginals()
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(OriginalsFile))
                   ?? new Dictionary<string, string>();
        }
        catch
        {
            return new Dictionary<string, string>();
        }
    }

    private static void SaveOriginals(Dictionary<string, string> originals)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(OriginalsFile)!);
            File.WriteAllText(OriginalsFile, JsonSerializer.Serialize(originals));
        }
        catch
        {
            // not being able to remember only means that switching on sets it to Automatic
        }
    }

    // "" when it worked, otherwise what went wrong. The row is updated with what Windows now says.
    public static string Set(StartupRow row, bool enable)
    {
        try
        {
            var name = row.ServiceName;
            if (StartupCatalog.NeverTouch.Contains(name)) return "Windows needs this service to start.";

            var originals = LoadOriginals();
            string target;
            if (enable)
            {
                target = originals.TryGetValue(name, out var was) && was is "auto" or "delayed-auto" ? was : "auto";
            }
            else
            {
                if (!originals.ContainsKey(name))
                {
                    originals[name] = Kind(name);
                    SaveOriginals(originals);
                }
                target = "demand";
            }

            var (code, output) = SystemItems.Run(Path.Combine(Environment.SystemDirectory, "sc.exe"),
                "config", name, "start=", target);
            if (code != 0)
            {
                var line = output.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
                return line ?? "Windows refused the change.";
            }

            if (enable && originals.Remove(name)) SaveOriginals(originals);
            Refresh(row);
            return "";
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    public static void Refresh(StartupRow row)
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + row.ServiceName);
        var start = key?.GetValue("Start") as int? ?? 3;
        row.StartText = StartText(start, key?.GetValue("DelayedAutostart") as int? == 1);
        row.Enabled = start == 2;
    }
}
