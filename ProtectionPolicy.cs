using System;
using System.Text.RegularExpressions;

namespace CleanUninstaller;

// Hard safety rules. Drivers, runtimes and locked components are removable only in Expert mode.
internal static class ProtectionPolicy
{
    private static readonly Regex DriverName = new(
        @"\b(drivers?|chipset|firmware|physx)\b|graphics driver|bluetooth|ethernet controller|wi-?fi adapter|wlan",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RuntimeName = new(
        @"Visual C\+\+|(?<![A-Za-z])\.NET|Microsoft\.NET|ASP\.NET|Redistributable|\bRuntime\b|Run Time|WebView|\bJRE\b|\bJDK\b|DirectX|OpenAL|Vulkan",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Returns ("", "") when the program may be handled normally.
    public static (string Kind, string Reason) Classify(
        string name, string installLocation, string uninstallCommand, bool noRemove)
    {
        var hay = installLocation + " " + uninstallCommand;

        if (DriverName.IsMatch(name)
            || Has(hay, @"\DriverStore\")
            || Has(hay, @"NVIDIA Corporation\Installer2")
            || Has(hay, "InstallHinfSection")
            || Has(hay, "pnputil"))
        {
            return ("Driver",
                "Removing a driver can break your graphics, sound, network or other hardware.");
        }

        if (RuntimeName.IsMatch(name))
        {
            return ("Runtime",
                "Runtimes and developer kits are shared by other apps. Removing one can stop other apps from working.");
        }

        if (noRemove)
        {
            return ("Locked", "The publisher marked this app as not removable.");
        }

        return ("", "");
    }

    // Leftover locations that must never be offered, whatever the reason they were found.
    public static bool IsProtectedLocation(string location)
    {
        if (string.IsNullOrEmpty(location)) return true;

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
        if (windows.Length > 0 && location.StartsWith(windows + @"\", StringComparison.OrdinalIgnoreCase))
            return true;

        return Has(location, @"\DriverStore\")
            || Has(location, @"NVIDIA Corporation\Installer2")
            || Has(location, @"\CurrentControlSet\Control\")
            || Has(location, @"\CurrentControlSet\Enum\")
            || Has(location, @"\DriverDatabase\");
    }

    private static bool Has(string text, string part) =>
        text.Contains(part, StringComparison.OrdinalIgnoreCase);
}
