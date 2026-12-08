using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace CleanUninstaller;

// "1 item", "2 items".
internal static class Words
{
    public static string Count(int n, string one, string many) => n + " " + (n == 1 ? one : many);
}

// Colors shared by the code, chosen to be readable on the white cards.
internal static class Palette
{
    public const string Green = "#1E6B2A", GreenSoft = "#E3F4E1";
    public const string Orange = "#8A5300", OrangeSoft = "#FFF1D6"; // same as the status labels
    public const string Yellow = "#E0B000"; // risk dots only: easier to tell from red than the orange
    public const string Red = "#A4262C", RedSoft = "#FDE7E7";
    public const string Blue = "#0A5A9C", BlueSoft = "#E1F0FB";

    private static readonly string[] Badges =
    {
        "#0078D4", "#8764B8", "#038387", "#CA5010", "#C239B3", "#498205", "#4F6BED", "#B4009E",
    };

    // Same program name always gets the same badge color.
    public static string BadgeFor(string name)
    {
        var sum = 0;
        foreach (var c in name) sum += c;
        return Badges[sum % Badges.Length];
    }

    public static SolidColorBrush Brush(string hex) =>
        (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
}

// Makes the Windows title bar dark so it matches the app (Windows 10 build 19041+ / Windows 11).
internal static class WindowStyler
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int valueSize);

    public static void UseDarkTitleBar(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).EnsureHandle();

            var dark = 1;
            DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));          // dark mode title bar

            var caption = 0x00050505;                                         // #050505, like the background
            DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));       // title bar color (Windows 11)

            var text = 0x00F2F2F2;
            DwmSetWindowAttribute(hwnd, 36, ref text, sizeof(int));          // title text color (Windows 11)
        }
        catch
        {
            // Purely cosmetic: never stop the app for this.
        }
    }
}
