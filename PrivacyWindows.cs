using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.Win32;

namespace CleanUninstaller;

// The real Windows behind the Privacy page. What was changed is remembered in
// HKLM\SOFTWARE\CleanWin\Privacy, where only administrators can write.
internal sealed class PrivacyWindows : IPrivacySystem
{
    private const string Store = @"HKLM\SOFTWARE\CleanWin\Privacy";

    private static (RegistryKey Root, string Path) Split(string key)
    {
        var slash = key.IndexOf('\\');
        var hive = key.StartsWith("HKCU", StringComparison.Ordinal) ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
        return (RegistryKey.OpenBaseKey(hive, RegistryView.Registry64), key.Substring(slash + 1));
    }

    private static T InKey<T>(string key, Func<RegistryKey?, T> read)
    {
        var (root, path) = Split(key);
        using (root)
        using (var opened = root.OpenSubKey(path))
            return read(opened);
    }

    private static void Change(string key, Action<RegistryKey> write, bool create)
    {
        var (root, path) = Split(key);
        using (root)
        using (var opened = create ? root.CreateSubKey(path) : root.OpenSubKey(path, writable: true))
        {
            if (opened is not null) write(opened);
        }
    }

    public object? Read(string key, string name) =>
        InKey(key, k => k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames));

    public SavedValue Snapshot(string key, string name) => InKey(key, k =>
    {
        var value = k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value is null) return new SavedValue { Existed = false };
        var kind = k!.GetValueKind(name);
        var data = value switch
        {
            byte[] bytes => Convert.ToBase64String(bytes),
            string[] lines => string.Join("\0", lines),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
        };
        return new SavedValue { Existed = true, Kind = kind.ToString(), Data = data };
    });

    public void Write(string key, string name, object value) =>
        Change(key, k => k.SetValue(name, value, value is int ? RegistryValueKind.DWord : RegistryValueKind.String), create: true);

    public void WriteSaved(string key, string name, SavedValue saved)
    {
        var kind = Enum.Parse<RegistryValueKind>(saved.Kind);
        object value = kind switch
        {
            RegistryValueKind.DWord => int.Parse(saved.Data, CultureInfo.InvariantCulture),
            RegistryValueKind.QWord => long.Parse(saved.Data, CultureInfo.InvariantCulture),
            RegistryValueKind.Binary or RegistryValueKind.None => Convert.FromBase64String(saved.Data),
            RegistryValueKind.MultiString => saved.Data.Split('\0'),
            _ => saved.Data,
        };
        Change(key, k => k.SetValue(name, value, kind), create: true);
    }

    public void DeleteValue(string key, string name) =>
        Change(key, k => k.DeleteValue(name, throwOnMissingValue: false), create: false);

    public bool KeyExists(string key) => InKey(key, k => k is not null);

    public void DeleteKeyIfEmpty(string key)
    {
        var empty = InKey(key, k => k is not null && k.ValueCount == 0 && k.SubKeyCount == 0);
        if (!empty) return;
        var (root, path) = Split(key);
        using (root) root.DeleteSubKey(path, throwOnMissingSubKey: false);
    }

    // ---------- Services ----------

    public string? ServiceStart(string name) =>
        InKey(@"HKLM\SYSTEM\CurrentControlSet\Services\" + name, k => k?.GetValue("Start") is not int start
            ? null
            : start switch
            {
                2 => k.GetValue("DelayedAutostart") is 1 ? "delayed-auto" : "auto",
                3 => "demand",
                4 => "disabled",
                _ => null, // drivers: not ours to change
            });

    public void SetServiceStart(string name, string start)
    {
        if (start is not ("auto" or "delayed-auto" or "demand" or "disabled"))
            throw new IOException("Unknown start type");
        var sc = Path.Combine(Environment.SystemDirectory, "sc.exe");
        var result = SystemItems.Run(sc, "config", name, "start=", start);
        if (result.Code != 0) throw new IOException("Windows did not allow changing the service " + name);
        // Right away too; if Windows refuses, the restart does it.
        if (start == "disabled") SystemItems.Run(sc, "stop", name);
        else if (start != "demand") SystemItems.Run(sc, "start", name);
    }

    // ---------- Scheduled tasks ----------

    public bool? TaskEnabled(string path)
    {
        var file = Path.Combine(Environment.SystemDirectory, "Tasks", path.TrimStart('\\'));
        if (!File.Exists(file)) return null;
        try
        {
            var xml = XDocument.Load(file);
            var ns = xml.Root!.Name.Namespace;
            var enabled = xml.Root.Element(ns + "Settings")?.Element(ns + "Enabled")?.Value;
            return !string.Equals(enabled, "false", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return null;
        }
    }

    public void SetTaskEnabled(string path, bool enabled)
    {
        var schtasks = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
        var result = SystemItems.Run(schtasks, "/Change", "/TN", path, enabled ? "/ENABLE" : "/DISABLE");
        if (result.Code != 0)
            throw new IOException("Windows did not allow changing the task " + path.Split('\\').Last());
    }

    // ---------- What was changed ----------

    public string? LoadBackup(string id) => Read(Store, id) as string;

    public void SaveBackup(string id, string json) => Write(Store, id, json);

    public void DeleteBackup(string id)
    {
        DeleteValue(Store, id);
        // Nothing left to remember: no empty keys stay behind.
        DeleteKeyIfEmpty(Store);
        DeleteKeyIfEmpty(@"HKLM\SOFTWARE\CleanWin");
    }
}
