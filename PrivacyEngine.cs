using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace CleanUninstaller;

// A registry value as it was, with its type, so that it can be written back exactly.
public sealed class SavedValue
{
    public bool Existed { get; set; }
    public string Kind { get; set; } = "";
    public string Data { get; set; } = "";
}

// What a tweak changed, saved before changing it.
public sealed class PrivacyBackup
{
    public Dictionary<string, SavedValue> Values { get; set; } = new();   // by "key|name"
    public Dictionary<string, string> Services { get; set; } = new();     // previous start type
    public List<string> Tasks { get; set; } = new();                      // tasks that were on
    public List<string> CreatedKeys { get; set; } = new();                // removed again if left empty
}

// The parts of Windows a tweak touches.
public interface IPrivacySystem
{
    object? Read(string key, string name);                 // int, long or string; null = not there
    SavedValue Snapshot(string key, string name);
    void Write(string key, string name, object value);
    void WriteSaved(string key, string name, SavedValue value);
    void DeleteValue(string key, string name);
    bool KeyExists(string key);
    void DeleteKeyIfEmpty(string key);
    string? ServiceStart(string name);                     // auto, delayed-auto, demand, disabled; null = no service
    void SetServiceStart(string name, string start);
    bool? TaskEnabled(string path);                        // null = no such task
    void SetTaskEnabled(string path, bool enabled);
    string? LoadBackup(string id);
    void SaveBackup(string id, string json);
    void DeleteBackup(string id);
}

// Switches the protections on and off. The state shown is read from Windows each time,
// and switching off puts back what was there before.
public sealed class PrivacyEngine
{
    private readonly IPrivacySystem _system;
    public PrivacyEngine(IPrivacySystem system) => _system = system;

    // A tweak made only of services or tasks that this Windows does not have cannot be offered.
    public bool IsAvailable(PrivacyTweak t) =>
        t.Values.Length > 0
        || t.Services.Any(s => _system.ServiceStart(s.Name) is not null)
        || t.Tasks.Any(x => _system.TaskEnabled(x) is not null);

    public bool IsOn(PrivacyTweak t) =>
        IsAvailable(t)
        && t.Values.All(v => Same(_system.Read(v.Key, v.Name), v.Target))
        && t.Services.All(s => _system.ServiceStart(s.Name) is null or "disabled")
        && t.Tasks.All(x => _system.TaskEnabled(x) != true);

    public bool ChangedByUs(PrivacyTweak t) => _system.LoadBackup(t.Id) is not null;

    private static bool Same(object? current, object target) =>
        current is not null && string.Equals(current.ToString(), target.ToString(), StringComparison.OrdinalIgnoreCase);

    private PrivacyBackup? Load(string id)
    {
        var json = _system.LoadBackup(id);
        if (json is null) return null;
        try { return JsonSerializer.Deserialize<PrivacyBackup>(json); }
        catch (JsonException) { return null; }
    }

    public void TurnOn(PrivacyTweak t)
    {
        var backup = Load(t.Id) ?? new PrivacyBackup();
        // Keys that CleanWin made for another tweak are ours too: the last one out removes them.
        var ours = PrivacyCatalog.All.SelectMany(x => Load(x.Id)?.CreatedKeys ?? new List<string>())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // 1. Remember how things are now.
        foreach (var v in t.Values)
        {
            if (Same(_system.Read(v.Key, v.Name), v.Target)) continue;
            backup.Values[v.Key + "|" + v.Name] = _system.Snapshot(v.Key, v.Name);
            var key = v.Key;
            while (key.Contains('\\') && (!_system.KeyExists(key) || ours.Contains(key)))
            {
                if (!backup.CreatedKeys.Contains(key)) backup.CreatedKeys.Add(key);
                key = key.Substring(0, key.LastIndexOf('\\'));
            }
        }
        foreach (var s in t.Services)
        {
            var start = _system.ServiceStart(s.Name);
            if (start is not null and not "disabled") backup.Services[s.Name] = start;
        }
        foreach (var task in t.Tasks)
        {
            if (_system.TaskEnabled(task) == true && !backup.Tasks.Contains(task)) backup.Tasks.Add(task);
        }
        _system.SaveBackup(t.Id, JsonSerializer.Serialize(backup)); // before the first change

        // 2. Change. If something is refused, everything goes back.
        try
        {
            foreach (var v in t.Values) _system.Write(v.Key, v.Name, v.Target);
            foreach (var s in t.Services)
            {
                if (_system.ServiceStart(s.Name) is not null and not "disabled") _system.SetServiceStart(s.Name, "disabled");
            }
            foreach (var task in t.Tasks)
            {
                if (_system.TaskEnabled(task) == true) _system.SetTaskEnabled(task, false);
            }
        }
        catch
        {
            try { TurnOff(t); }
            catch { /* the backup stays: "Undo" can try again */ }
            throw;
        }
    }

    public void TurnOff(PrivacyTweak t)
    {
        var backup = Load(t.Id);
        if (backup is null)
        {
            SetWindowsDefaults(t); // switched on by something else
            return;
        }

        foreach (var v in t.Values)
        {
            if (!backup.Values.TryGetValue(v.Key + "|" + v.Name, out var saved)) continue;
            if (saved.Existed) _system.WriteSaved(v.Key, v.Name, saved);
            else _system.DeleteValue(v.Key, v.Name);
        }
        foreach (var s in t.Services)
        {
            if (backup.Services.TryGetValue(s.Name, out var start) && _system.ServiceStart(s.Name) is not null)
                _system.SetServiceStart(s.Name, start);
        }
        foreach (var task in t.Tasks)
        {
            if (backup.Tasks.Contains(task) && _system.TaskEnabled(task) == false) _system.SetTaskEnabled(task, true);
        }
        // Only keys made by CleanWin, deepest first, and only if nothing else is in them.
        foreach (var key in backup.CreatedKeys.OrderByDescending(k => k.Length)) _system.DeleteKeyIfEmpty(key);
        _system.DeleteBackup(t.Id);

        // If everything was already like this before CleanWin, "off" still has to mean off.
        if (IsOn(t)) SetWindowsDefaults(t);
    }

    private void SetWindowsDefaults(PrivacyTweak t)
    {
        foreach (var v in t.Values)
        {
            if (!Same(_system.Read(v.Key, v.Name), v.Target)) continue;
            if (v.Default is null) _system.DeleteValue(v.Key, v.Name);
            else _system.Write(v.Key, v.Name, v.Default);
        }
        foreach (var s in t.Services)
        {
            if (_system.ServiceStart(s.Name) == "disabled") _system.SetServiceStart(s.Name, s.Default);
        }
        foreach (var task in t.Tasks)
        {
            if (_system.TaskEnabled(task) == false) _system.SetTaskEnabled(task, true);
        }
    }
}
