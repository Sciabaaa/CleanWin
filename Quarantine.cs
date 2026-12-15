using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace CleanUninstaller;

public sealed class RegistryValueCopy
{
    public string Name { get; set; } = "";
    public RegistryValueKind Kind { get; set; }
    public string? Text { get; set; }
    public string[]? Lines { get; set; }
    public byte[]? Bytes { get; set; }
    public long Number { get; set; }
}

public sealed class RegistryKeyCopy
{
    public string Name { get; set; } = "";
    public List<RegistryValueCopy> Values { get; set; } = new();
    public List<RegistryKeyCopy> Keys { get; set; } = new();
}

public sealed class QuarantineItem
{
    public string Original { get; set; } = "";   // path, or registry key
    public string Stored { get; set; } = "";     // where a file or folder is kept
    public bool IsFolder { get; set; }
    public RegistryKeyCopy? Key { get; set; }
    public RegistryValueCopy? Value { get; set; }
    public string Type { get; set; } = "";       // "", service, task, firewall, path
    public string Xml { get; set; } = "";        // a scheduled task
    public string[]? Entries { get; set; }       // entries cut out of PATH
}

public sealed class QuarantineSession
{
    public string Id { get; set; } = "";
    public string Program { get; set; } = "";
    public DateTime Created { get; set; }
    public List<QuarantineItem> Items { get; set; } = new();

    public string DateText => Created.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    public string ExpiresText => Created.AddDays(Quarantine.Days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public int Count => Items.Count;

    // Windows reads services and firewall rules again only after a restart.
    [JsonIgnore] public bool NeedsRestart => Items.Any(i => i.Type is "service" or "firewall");
}

// Removes leftovers so that they can be brought back.
// Files are MOVED (never copied) to a folder on the same disk; registry data is saved before deletion.
// The record is written BEFORE each action, so an interruption never loses track of anything.
public static class Quarantine
{
    public static int Days => AppSettings.Current.VaultDays;
    private const string OtherDiskFolder = "CleanUninstallerQuarantine";

    private static string AppFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CleanUninstaller");

    // ----- The store: only administrators can write in it, so its records can be trusted -----

    private const string AdminFolderName = "CleanUninstallerAdminQuarantine";

    private static string AdminRoot(string disk) => Path.Combine(disk, AdminFolderName);

    private static string Index =>
        AdminRoot(Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows))!);

    private static void SecureFolder(string path)
    {
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var folder = new DirectoryInfo(path);

        if (!folder.Exists)
        {
            var security = new DirectorySecurity();
            security.SetOwner(admins);
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            foreach (var (who, rights) in new[]
                     {
                         (admins, FileSystemRights.FullControl),
                         (system, FileSystemRights.FullControl),
                         (new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute),
                     })
            {
                security.AddAccessRule(new FileSystemAccessRule(who, rights, inherit, PropagationFlags.None,
                    AccessControlType.Allow));
            }
            folder.Create(security);
        }

        folder.Refresh();
        var owner = folder.GetAccessControl().GetOwner(typeof(SecurityIdentifier));
        if ((folder.Attributes & FileAttributes.ReparsePoint) != 0 || (!admins.Equals(owner) && !system.Equals(owner)))
            throw new IOException("The folder " + path + " was not created by CleanWin: remove it and try again");
    }

    internal static bool IsOwnFolder(string path) =>
        (path + @"\").StartsWith(AppFolder + @"\", StringComparison.OrdinalIgnoreCase)
        || (path + @"\").Contains(@"\" + OtherDiskFolder + @"\", StringComparison.OrdinalIgnoreCase)
        || (path + @"\").Contains(@"\" + AdminFolderName + @"\", StringComparison.OrdinalIgnoreCase);

    public static QuarantineSession NewSession(string program) => new()
    {
        Id = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-"
             + Guid.NewGuid().ToString("N").Substring(0, 6),
        Program = program,
        Created = DateTime.Now,
    };

    // ---------- Remove ----------

    private const string Denied = "Access denied (the file may be in use or protected by Windows)";

    // permanent: delete files without keeping a copy (only after the person asked for it twice).
    public static string Remove(Residue r, QuarantineSession session, bool permanent)
    {
        try
        {
            switch (r.Kind)
            {
                case ResidueKind.Folder or ResidueKind.File: RemovePath(r.Location, session, permanent); break;
                case ResidueKind.Service: SystemItems.RemoveService(r.Location, session); break;
                case ResidueKind.ScheduledTask: SystemItems.RemoveTask(r.Location, session); break;
                case ResidueKind.FirewallRule: SystemItems.RemoveFirewallRule(r.Location, session); break;
                case ResidueKind.PathEntry: SystemItems.RemovePathEntry(r.Location, r.Target, session); break;
                default: RemoveRegistry(r.Location, session); break;
            }
            return "";
        }
        catch (UnauthorizedAccessException)
        {
            return Denied;
        }
        catch (System.Security.SecurityException)
        {
            return Denied;
        }
        catch (IOException ex) when (ex.HResult == unchecked((int)0x80070005))
        {
            return Denied;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    private static void RemovePath(string path, QuarantineSession session, bool permanent)
    {
        var isFolder = Directory.Exists(path);
        if (!isFolder && !File.Exists(path)) return; // already gone

        if (permanent)
        {
            // Links inside a folder are removed as links: their targets are never touched.
            if (isFolder) Directory.Delete(path, recursive: true);
            else File.Delete(path);
            return;
        }

        if (SafetyGuard.GoesThroughLink(path))
            throw new IOException("The path goes through a link to another place");

        var root = AdminRoot(Path.GetPathRoot(path)!);
        SecureFolder(root);
        var holder = Path.Combine(root, session.Id, "files");
        var slot = Path.Combine(holder, Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(slot);

        var item = new QuarantineItem
        {
            Original = path,
            Stored = Path.Combine(slot, Path.GetFileName(path)),
            IsFolder = isFolder,
        };
        Record(session, item, () =>
        {
            if (isFolder) Directory.Move(path, item.Stored);
            else File.Move(path, item.Stored);
        });
    }

    private static void RemoveRegistry(string location, QuarantineSession session)
    {
        var (path, valueName) = SplitRegistry(location);

        if (valueName is not null)
        {
            using var key = OpenKey(path, writable: true);
            if (key is null || !key.GetValueNames().Contains(valueName, StringComparer.OrdinalIgnoreCase)) return;

            var item = new QuarantineItem { Original = path, Value = CopyValue(key, valueName) };
            if (item.Value.Lines is { Length: > 1 } && !IsOneRecordList(path))
                throw new IOException("This value is a list shared with other entries");
            Record(session, item, () => key.DeleteValue(valueName, throwOnMissingValue: false));
        }
        else
        {
            RegistryKeyCopy copy;
            using (var key = OpenKey(path, writable: false))
            {
                if (key is null) return;
                copy = CopyKey(key, path.Substring(path.LastIndexOf('\\') + 1)); // throws if not fully readable
            }

            var slash = path.LastIndexOf('\\');
            using var parent = OpenKey(path.Substring(0, slash), writable: true)
                               ?? throw new IOException("The registry key could not be opened");

            var item = new QuarantineItem { Original = path, Key = copy };
            Record(session, item, () => parent.DeleteSubKeyTree(path.Substring(slash + 1), throwOnMissingSubKey: false));
        }
    }

    // Windows' caches of shortcuts (SHC) and of installed programs (ARP): each numbered value is one record.
    internal static bool IsOneRecordList(string keyPath) =>
        keyPath.EndsWith(@"\CurrentVersion\UFH\SHC", StringComparison.OrdinalIgnoreCase)
        || keyPath.EndsWith(@"\CurrentVersion\UFH\ARP", StringComparison.OrdinalIgnoreCase);

    internal static void Record(QuarantineSession session, QuarantineItem item, Action action)
    {
        session.Items.Add(item);
        Save(session);
        try
        {
            action();
        }
        catch
        {
            // A registry tree may be partly deleted: keep its copy so it can be restored.
            if (item.Key is null || item.Type.Length > 0)
            {
                session.Items.Remove(item);
                Save(session);
            }
            throw;
        }
    }

    // ---------- Registry helpers ----------

    internal static (string Key, string? Value) SplitRegistry(string location)
    {
        const string marker = "   [value: ";
        var i = location.IndexOf(marker, StringComparison.Ordinal);
        if (i < 0 || !location.EndsWith(']')) return (location, null);

        var name = location.Substring(i + marker.Length, location.Length - i - marker.Length - 1);
        return (location.Substring(0, i), name == "(default)" ? "" : name);
    }

    internal static RegistryKey? OpenKey(string path, bool writable)
    {
        var slash = path.IndexOf('\\');
        var hive = path.Substring(0, slash) switch
        {
            "HKCU" => RegistryHive.CurrentUser,
            "HKLM" => RegistryHive.LocalMachine,
            _ => throw new ArgumentException("Unknown registry hive"),
        };
        using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        return root.OpenSubKey(path.Substring(slash + 1), writable);
    }

    internal static RegistryValueCopy CopyValue(RegistryKey key, string name)
    {
        var data = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        var copy = new RegistryValueCopy { Name = name, Kind = key.GetValueKind(name) };
        switch (data)
        {
            case string text: copy.Text = text; break;
            case string[] lines: copy.Lines = lines; break;
            case byte[] bytes: copy.Bytes = bytes; break;
            case int number: copy.Number = number; break;
            case long big: copy.Number = big; break;
            default: throw new IOException("A registry value cannot be backed up, so nothing was removed");
        }
        return copy;
    }

    internal static RegistryKeyCopy CopyKey(RegistryKey key, string name, int depth = 0)
    {
        if (depth > 30) throw new IOException("The registry key is too deep to back up");

        var copy = new RegistryKeyCopy { Name = name };
        foreach (var value in key.GetValueNames()) copy.Values.Add(CopyValue(key, value));
        foreach (var child in key.GetSubKeyNames())
        {
            using var sub = key.OpenSubKey(child) ?? throw new IOException("A subkey cannot be read");
            copy.Keys.Add(CopyKey(sub, child, depth + 1));
        }
        return copy;
    }

    private static void WriteValue(RegistryKey key, RegistryValueCopy v)
    {
        if (key.GetValueNames().Contains(v.Name, StringComparer.OrdinalIgnoreCase)) return; // never overwrite

        object data = v.Kind switch
        {
            RegistryValueKind.String or RegistryValueKind.ExpandString => v.Text ?? "",
            RegistryValueKind.MultiString => v.Lines ?? Array.Empty<string>(),
            RegistryValueKind.DWord => unchecked((int)v.Number),
            RegistryValueKind.QWord => v.Number,
            _ => v.Bytes ?? Array.Empty<byte>(),
        };
        key.SetValue(v.Name, data, v.Kind);
    }

    private static void WriteKey(RegistryKey key, RegistryKeyCopy copy)
    {
        foreach (var value in copy.Values) WriteValue(key, value);
        foreach (var child in copy.Keys)
        {
            using var sub = key.CreateSubKey(child.Name);
            WriteKey(sub, child);
        }
    }

    // ---------- Restore, delete, expire ----------

    // Returns the number of items that could not be restored (they stay in quarantine).
    public static int Restore(QuarantineSession session) => Restore(session, session.Items);

    // Only the chosen items; the others stay in the vault.
    public static int Restore(QuarantineSession session, IReadOnlyCollection<QuarantineItem> chosen)
    {
        // A file cannot come back alone if its folder is in the vault too: the folder comes back with it,
        // otherwise the new folder made for the file would later be in the way of the old one.
        var wanted = new HashSet<QuarantineItem>(chosen);
        foreach (var folder in session.Items.Where(f => f.IsFolder && f.Stored.Length > 0))
        {
            if (chosen.Any(i => i.Stored.Length > 0
                    && i.Original.StartsWith(folder.Original + @"\", StringComparison.OrdinalIgnoreCase)))
                wanted.Add(folder);
        }

        var failed = 0;
        foreach (var item in Enumerable.Reverse(session.Items).Where(wanted.Contains).ToList())
        {
            try
            {
                if (item.Type == "path")
                {
                    SystemItems.RestorePathEntry(item);
                }
                else if (item.Type == "task")
                {
                    SystemItems.RestoreTask(item, Path.Combine(Index, session.Id));
                }
                else if (item.Key is not null || item.Value is not null)
                {
                    if (item.Type == "service")
                    {
                        using var existing = OpenKey(item.Original, writable: false);
                        if (existing is not null) throw new IOException("Restart Windows first");
                    }
                    var slash = item.Original.IndexOf('\\');
                    var hive = item.Original.StartsWith("HKCU", StringComparison.Ordinal)
                        ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
                    using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                    using var key = root.CreateSubKey(item.Original.Substring(slash + 1));
                    if (item.Key is not null) WriteKey(key, item.Key);
                    else WriteValue(key, item.Value!);
                }
                else
                {
                    if (SafetyGuard.GoesThroughLink(item.Original))
                        throw new IOException("The path goes through a link to another place");
                    if (!IsStoredHere(item.Stored) || File.Exists(item.Original) || Directory.Exists(item.Original))
                        throw new IOException("Something else is already there");

                    Directory.CreateDirectory(Path.GetDirectoryName(item.Original)!);
                    if (item.IsFolder) Directory.Move(item.Stored, item.Original);
                    else File.Move(item.Stored, item.Original);
                    RemoveEmptyHolders(Path.GetDirectoryName(item.Stored)!);
                }
                session.Items.Remove(item);
                Save(session);
            }
            catch
            {
                failed++;
            }
        }
        if (session.Items.Count == 0) Delete(session);
        return failed;
    }

    // Deletes for good only the chosen items.
    public static void Delete(QuarantineSession session, IReadOnlyCollection<QuarantineItem> chosen)
    {
        foreach (var item in chosen.Where(session.Items.Contains).ToList())
        {
            if (item.Stored.Length > 0 && IsStoredHere(item.Stored))
            {
                var slot = Path.GetDirectoryName(item.Stored)!;
                if (Directory.Exists(slot)) Directory.Delete(slot, recursive: true);
                RemoveEmptyHolders(slot);
            }
            session.Items.Remove(item);
            Save(session);
        }
        if (session.Items.Count == 0) Delete(session);
    }

    // After an item is restored or deleted its holder is empty, and so may be the folders
    // of its removal above it (<vault>\<removal>\files\<slot>): none of them is left behind.
    private static void RemoveEmptyHolders(string slot)
    {
        try
        {
            var folder = slot;
            for (var level = 0; level < 3 && folder is not null; level++, folder = Path.GetDirectoryName(folder))
            {
                if (Path.GetFileName(folder) == AdminFolderName) return;
                if (!Directory.Exists(folder)) continue;
                if (Directory.EnumerateFileSystemEntries(folder).Any()) return;
                Directory.Delete(folder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // An empty folder left in the vault does no harm.
        }
    }

    // Size on disk of what is kept for one item; -1 when it is only a note (registry, task...).
    public static long ItemKb(QuarantineItem item)
    {
        if (item.Stored.Length == 0) return -1;
        try
        {
            var slot = new DirectoryInfo(Path.GetDirectoryName(item.Stored)!);
            if (!slot.Exists) return -1;
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
            };
            return slot.EnumerateFiles("*", options).Sum(f => f.Length) / 1024;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return -1;
        }
    }

    public static void Delete(QuarantineSession session)
    {
        foreach (var item in session.Items.Where(i => i.Stored.Length > 0 && IsStoredHere(i.Stored)))
        {
            var slot = Path.GetDirectoryName(item.Stored)!;
            if (Directory.Exists(slot)) Directory.Delete(slot, recursive: true);
            RemoveEmptyHolders(slot);
        }
        var folder = Path.Combine(Index, Path.GetFileName(session.Id));
        if (session.Id.Length > 0 && Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    // A record can only point inside a quarantine folder.
    private static bool IsStoredHere(string path) =>
        path.Length > 0 && Path.GetFullPath(path) == path && IsOwnFolder(path)
        && path.Contains(@"\" + AdminFolderName + @"\", StringComparison.OrdinalIgnoreCase);

    public static List<QuarantineSession> Load()
    {
        var list = new List<QuarantineSession>();
        if (!Directory.Exists(Index)) return list;
        try { SecureFolder(Index); } // refuses a folder prepared by someone else
        catch (IOException) { return list; }

        foreach (var folder in Directory.EnumerateDirectories(Index))
        {
            try
            {
                var file = Path.Combine(folder, "record.json");
                if (!File.Exists(file)) continue;
                var session = JsonSerializer.Deserialize<QuarantineSession>(File.ReadAllText(file));
                if (session is not null && session.Id == Path.GetFileName(folder) && session.Items.Count > 0)
                    list.Add(session);
            }
            catch
            {
                // A damaged record is left untouched.
            }
        }
        return list.OrderByDescending(s => s.Created).ToList();
    }

    public static void PurgeExpired()
    {
        foreach (var session in Load().Where(s => s.Created < DateTime.Now.AddDays(-Days)))
        {
            try { Delete(session); }
            catch { /* try again next time */ }
        }
    }

    public static long SizeKb()
    {
        long bytes = 0;
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        foreach (var item in Load().SelectMany(s => s.Items).Where(i => i.Stored.Length > 0))
        {
            try
            {
                var slot = new DirectoryInfo(Path.GetDirectoryName(item.Stored)!);
                if (slot.Exists) bytes += slot.EnumerateFiles("*", options).Sum(f => f.Length);
            }
            catch
            {
                // Not measurable.
            }
        }
        return bytes / 1024;
    }

    private static void Save(QuarantineSession session)
    {
        SecureFolder(Index);
        var folder = Path.Combine(Index, session.Id);
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "record.json");
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(session));
        File.Move(file + ".tmp", file, overwrite: true);
    }
}
