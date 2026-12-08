using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace CleanUninstaller;

// The few choices the app remembers between one start and the next.
public sealed class AppSettings
{
    public static readonly int[] VaultChoices = { 7, 14, 30, 90 };
    public static readonly string[] SearchChoices = { "Light", "Medium", "Heavy" };

    public bool ExpertMode { get; set; }
    public int VaultDays { get; set; } = 30;
    public string SearchPreset { get; set; } = "Medium";

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CleanUninstaller", "settings.json");

    public static AppSettings Current { get; } = Load();

    private static AppSettings Load()
    {
        try
        {
            var read = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
            if (read is not null)
            {
                // Only the offered values are accepted: a damaged file must not shorten the time items are kept.
                if (!VaultChoices.Contains(read.VaultDays)) read.VaultDays = 30;
                if (!SearchChoices.Contains(read.SearchPreset)) read.SearchPreset = "Medium";
                return read;
            }
        }
        catch
        {
            // No file yet, or unreadable: the defaults apply.
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch
        {
            // The choice still applies until the app is closed.
        }
    }
}
