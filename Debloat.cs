using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Media;

namespace CleanUninstaller;

// One preinstalled app that Windows allows to remove.
public sealed class DebloatRow : INotifyPropertyChanged
{
    public required InstalledProgram App { get; init; }

    // 1 = Safe, 2 = Check, 3 = Careful.
    public required int Risk { get; init; }
    public required string Reason { get; init; }

    // Name of the copy Windows keeps for new accounts, or "".
    public string Provisioned { get; init; } = "";

    public ImageSource? Icon { get; init; }

    private bool _selected; // nothing is ever ticked in advance
    public bool IsSelected { get => _selected; set { _selected = value; Changed(); } }

    private string _error = "";
    public string Error { get => _error; set { _error = value; Changed(); } }

    public string Name => App.Name;
    public string Summary => (Error.Length > 0 ? Error + " · " : "") + Reason;
    public string RiskText => Risk + " · " + (Risk switch { 1 => "Safe", 2 => "Check", _ => "Careful" });
    public string RiskColor => Risk switch { 1 => Palette.Green, 2 => Palette.Yellow, _ => Palette.Red };
    public string RiskBackground => Risk switch { 1 => Palette.GreenSoft, 2 => Palette.OrangeSoft, _ => Palette.RedSoft };

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}

// The risk of each preinstalled app, written by hand. An app that is not listed is "Careful".
internal static class DebloatCatalog
{
    private static readonly Dictionary<string, (int Risk, string Reason)> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        // 1: extras that nothing else needs.
        ["Microsoft.BingNews"] = (1, "News app"),
        ["Microsoft.BingWeather"] = (1, "Weather app"),
        ["Microsoft.BingSearch"] = (1, "Web results from Bing"),
        ["Microsoft.GetHelp"] = (1, "Microsoft support app"),
        ["Microsoft.Getstarted"] = (1, "Windows tips"),
        ["Microsoft.MicrosoftSolitaireCollection"] = (1, "Card games"),
        ["Microsoft.MicrosoftOfficeHub"] = (1, "Shortcut app for Microsoft 365"),
        ["Microsoft.WindowsFeedbackHub"] = (1, "Sends feedback to Microsoft"),
        ["Microsoft.WindowsMaps"] = (1, "Maps app"),
        ["Microsoft.ZuneVideo"] = (1, "Films and TV app"),
        ["Clipchamp.Clipchamp"] = (1, "Video editor"),
        ["Microsoft.PowerAutomateDesktop"] = (1, "Task automation"),
        ["Microsoft.MixedReality.Portal"] = (1, "Mixed reality headsets"),
        ["Microsoft.Microsoft3DViewer"] = (1, "3D model viewer"),
        ["Microsoft.SkypeApp"] = (1, "Skype, no longer offered by Microsoft"),
        ["Microsoft.Windows.DevHome"] = (1, "Developer dashboard"),
        ["MicrosoftCorporationII.MicrosoftFamily"] = (1, "Family safety app"),
        ["MicrosoftCorporationII.QuickAssist"] = (1, "Remote help: you lose it if someone assists you this way"),
        ["Microsoft.Copilot"] = (1, "Copilot assistant"),

        // 2: useful to some people, or they hold personal data.
        ["Microsoft.People"] = (2, "Contacts, used by other Microsoft apps"),
        ["Microsoft.Todos"] = (2, "To Do lists: check that yours are synced"),
        ["Microsoft.MicrosoftStickyNotes"] = (2, "Sticky Notes: notes that are not synced are lost"),
        ["Microsoft.WindowsSoundRecorder"] = (2, "Sound recorder and its recordings"),
        ["Microsoft.WindowsAlarms"] = (2, "Clock, alarms and timers"),
        ["Microsoft.WindowsCamera"] = (2, "Camera app"),
        ["Microsoft.WindowsCalculator"] = (2, "Calculator"),
        ["Microsoft.WindowsNotepad"] = (2, "Notepad"),
        ["Microsoft.Paint"] = (2, "Paint"),
        ["Microsoft.ScreenSketch"] = (2, "Snipping Tool: screenshots"),
        ["Microsoft.Windows.Photos"] = (2, "Default photo viewer"),
        ["Microsoft.ZuneMusic"] = (2, "Default media player"),
        ["Microsoft.WindowsTerminal"] = (2, "Terminal window used to open PowerShell"),
        ["Microsoft.YourPhone"] = (2, "Phone Link: connects your phone"),
        ["MSTeams"] = (2, "Microsoft Teams"),
        ["Microsoft.OutlookForWindows"] = (2, "New Outlook: check your mail accounts first"),
        ["microsoft.windowscommunicationsapps"] = (2, "Old Mail and Calendar"),
        ["Microsoft.GamingApp"] = (2, "Xbox app: needed for PC Game Pass"),
        ["Microsoft.XboxGamingOverlay"] = (2, "Game Bar: some games and shortcuts ask for it"),
        ["Microsoft.XboxGameOverlay"] = (2, "Part of the Game Bar"),
        ["Microsoft.XboxSpeechToTextOverlay"] = (2, "Speech to text in games"),
        ["MicrosoftWindows.Client.WebExperience"] = (2, "Widgets on the taskbar"),
        ["Microsoft.StartExperiencesApp"] = (2, "News and widgets content"),
        ["Microsoft.HEIFImageExtension"] = (2, "Needed to open HEIF photos, such as iPhone photos"),
        ["Microsoft.HEVCVideoExtension"] = (2, "Needed to play HEVC video"),
        ["Microsoft.VP9VideoExtensions"] = (2, "Needed to play some web video"),
        ["Microsoft.AV1VideoExtension"] = (2, "Needed to play AV1 video"),
        ["Microsoft.AVCEncoderVideoExtension"] = (2, "Video encoding"),
        ["Microsoft.MPEG2VideoExtension"] = (2, "Needed to play MPEG-2 video"),
        ["Microsoft.WebMediaExtensions"] = (2, "Needed for some audio and video files"),
        ["Microsoft.WebpImageExtension"] = (2, "Needed to open WebP images"),
        ["Microsoft.RawImageExtension"] = (2, "Needed to preview camera RAW photos"),

        // 3: other things stop working without them.
        ["Microsoft.WindowsStore"] = (3, "Microsoft Store: hard to get back, and Store apps stop updating"),
        ["Microsoft.StorePurchaseApp"] = (3, "Purchases in the Store"),
        ["Microsoft.DesktopAppInstaller"] = (3, "winget and the installer of app packages"),
        ["Microsoft.XboxIdentityProvider"] = (3, "Xbox sign-in used by many games, including Minecraft"),
        ["Microsoft.Xbox.TCUI"] = (3, "Xbox screens inside games"),
        ["Microsoft.GamingServices"] = (3, "Needed by Xbox and Game Pass games"),
        ["Microsoft.SecHealthUI"] = (3, "Windows Security window"),
    };

    public static bool Knows(string name) => Known.ContainsKey(name);

    public static (int Risk, string Reason) Rate(string name, bool system) =>
        Known.TryGetValue(name, out var found) ? found
        : system ? (3, "Part of Windows: the effect of removing it is unknown")
        : (3, "Not in the CleanWin list: the effect of removing it is unknown");
}

internal static partial class StoreApps
{
    private const string DebloatScript =
        "$prov = @{}; try { Get-AppxProvisionedPackage -Online | ForEach-Object { $prov[$_.DisplayName] = $_.PackageName } } catch { }; "
        + "$r = @(Get-AppxPackage | Where-Object { -not $_.IsFramework -and -not $_.IsResourcePackage -and -not $_.NonRemovable } | "
        + "ForEach-Object { [pscustomobject]@{ Name = $_.Name; FullName = $_.PackageFullName; Family = $_.PackageFamilyName; "
        + "Version = \"$($_.Version)\"; Location = $_.InstallLocation; IsSystem = (\"$($_.SignatureKind)\" -eq 'System'); "
        + "Provisioned = \"$($prov[$_.Name])\" } }); ConvertTo-Json -InputObject $r -Compress";

    // READ-ONLY. Preinstalled apps: those Windows keeps for new accounts, system apps and Microsoft's apps.
    public static List<DebloatRow> ScanPreinstalled()
    {
        var (code, output, error) = PowerShell(DebloatScript);
        if (code != 0) throw new IOException("Windows could not list the apps. " + FirstLine(error));

        var packages = JsonSerializer.Deserialize<List<Package>>(output.Trim('﻿', ' ', '\r', '\n'))
                       ?? new List<Package>();
        var rows = new List<DebloatRow>();
        foreach (var package in packages)
        {
            if (string.IsNullOrEmpty(package.Name) || string.IsNullOrEmpty(package.FullName)) continue;

            var provisioned = package.Provisioned ?? "";
            if (provisioned.Length == 0 && !package.IsSystem && !DebloatCatalog.Knows(package.Name)
                && !package.Name.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase)) continue;

            var app = Describe(package);
            var (risk, reason) = DebloatCatalog.Rate(package.Name, package.IsSystem);
            rows.Add(new DebloatRow
            {
                App = app,
                Risk = risk,
                Reason = reason,
                Provisioned = provisioned,
                Icon = LoadLogo(app.DisplayIcon),
            });
        }
        return rows.OrderBy(r => r.Risk).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // Returns "" on success, otherwise what went wrong. removed: gone for the current user.
    public static string RemovePreinstalled(DebloatRow row, bool alsoNewAccounts, out bool removed)
    {
        removed = false;
        try
        {
            ForceClose.ForStorePackage(row.App.PackageFullName);
            var full = Quote(row.App.PackageFullName);
            var (code, _, error) = PowerShell("Remove-AppxPackage -Package " + full
                + "; if (Get-AppxPackage | Where-Object { $_.PackageFullName -eq " + full + " }) "
                + "{ throw 'The app is still installed.' }");
            if (code != 0) return "Not removed: " + FirstLine(error);
            removed = true;

            if (!alsoNewAccounts || row.Provisioned.Length == 0) return "";
            (code, _, error) = PowerShell("Remove-AppxProvisionedPackage -Online -PackageName "
                + Quote(row.Provisioned) + " | Out-Null");
            return code == 0 ? "" : "Removed for you, but not for new accounts: " + FirstLine(error);
        }
        catch (Exception ex)
        {
            return (removed ? "Removed for you, then: " : "Not removed: ") + ex.Message;
        }
    }

    private static string Quote(string text) => "'" + text.Replace("'", "''") + "'";
}
