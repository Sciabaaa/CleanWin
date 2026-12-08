using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace CleanUninstaller;

// Services, scheduled tasks, firewall rules and PATH entries.
// Windows' own tools do the removal; a copy is always saved first.
internal static class SystemItems
{
    public const string ServicesKey = @"HKLM\SYSTEM\CurrentControlSet\Services\";
    public const string FirewallKey =
        @"HKLM\SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules";
    public const string UserEnvironmentKey = @"HKCU\Environment";
    public const string MachineEnvironmentKey = @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment";
    public const string TaskPrefix = "Task Scheduler: ";

    private static string System32(string file) => Path.Combine(Environment.SystemDirectory, file);

    internal static (int Code, string Output) Run(string exe, params string[] arguments)
    {
        var start = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new IOException("A Windows tool could not start");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(60000))
        {
            process.Kill();
            throw new IOException("A Windows tool did not answer");
        }
        return (process.ExitCode, output.Result + errors.Result);
    }

    // ---------- Services ----------

    public static void RemoveService(string location, QuarantineSession session)
    {
        var name = location.Substring(ServicesKey.Length);
        RegistryKeyCopy copy;
        using (var key = Quarantine.OpenKey(location, writable: false))
        {
            if (key is null) return; // already gone
            copy = Quarantine.CopyKey(key, name);
        }

        var sc = System32("sc.exe");
        Run(sc, "stop", name); // fails harmlessly if it is not running
        for (var i = 0; i < 20 && !Run(sc, "query", name).Output.Contains("STOPPED"); i++) Thread.Sleep(500);

        var item = new QuarantineItem { Type = "service", Original = location, Key = copy };
        Quarantine.Record(session, item, () =>
        {
            var code = Run(sc, "delete", name).Code;
            if (code is not (0 or 1060 or 1072)) // done, did not exist, already marked for deletion
                throw new IOException("Windows refused to delete the service (code " + code + ")");
        });
    }

    // ---------- Scheduled tasks ----------

    private static string TaskFile(string name) =>
        Path.Combine(Environment.SystemDirectory, "Tasks") + name;

    public static void RemoveTask(string location, QuarantineSession session)
    {
        var name = location.Substring(TaskPrefix.Length);
        if (!File.Exists(TaskFile(name))) return; // already gone

        var item = new QuarantineItem { Type = "task", Original = name, Xml = File.ReadAllText(TaskFile(name)) };
        Quarantine.Record(session, item, () =>
        {
            if (Run(System32("schtasks.exe"), "/Delete", "/TN", name, "/F").Code != 0)
                throw new IOException("Windows refused to delete the task");
        });
    }

    public static void RestoreTask(QuarantineItem item, string workFolder)
    {
        if (File.Exists(TaskFile(item.Original))) throw new IOException("A task with this name already exists");

        var file = Path.Combine(workFolder, "task.xml");
        File.WriteAllText(file, item.Xml, Encoding.Unicode);
        try
        {
            if (Run(System32("schtasks.exe"), "/Create", "/TN", item.Original, "/XML", file).Code != 0)
                throw new IOException("Windows refused to recreate the task");
        }
        finally
        {
            File.Delete(file);
        }
    }

    // ---------- Firewall rules ----------

    public static void RemoveFirewallRule(string location, QuarantineSession session)
    {
        var (path, name) = Quarantine.SplitRegistry(location);
        QuarantineItem item;
        using (var key = Quarantine.OpenKey(path, writable: false))
        {
            if (key is null || name is null || !key.GetValueNames().Contains(name)) return;
            item = new QuarantineItem { Type = "firewall", Original = path, Value = Quarantine.CopyValue(key, name) };
        }

        var script = "$ErrorActionPreference='Stop'; Remove-NetFirewallRule -Name '" + name!.Replace("'", "''") + "'";
        Quarantine.Record(session, item, () =>
        {
            var result = Run(System32(@"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile", "-NonInteractive",
                "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script)));
            if (result.Code != 0) throw new IOException("Windows refused to delete the firewall rule");
        });
    }

    // ---------- PATH ----------

    // True if one entry of the PATH list is the folder itself or something inside it.
    private static bool IsInside(string entry, string folder)
    {
        var clean = ProgramFolders.CleanPath(entry);
        return clean.Equals(folder, StringComparison.OrdinalIgnoreCase)
               || clean.StartsWith(folder + @"\", StringComparison.OrdinalIgnoreCase);
    }

    // Only the entries that point into the folder are cut out. Everything else stays exactly as it was.
    public static void RemovePathEntry(string location, string folder, QuarantineSession session)
    {
        var (path, name) = Quarantine.SplitRegistry(location);
        using var key = Quarantine.OpenKey(path, writable: true)
                        ?? throw new IOException("The registry key could not be opened");

        if (key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string text) return;

        var entries = text.Split(';');
        var removed = entries.Where(e => IsInside(e, folder)).ToArray();
        if (removed.Length == 0) return;

        var kind = key.GetValueKind(name);
        var item = new QuarantineItem { Type = "path", Original = path, Entries = removed };
        Quarantine.Record(session, item, () =>
            key.SetValue(name, string.Join(";", entries.Where(e => !IsInside(e, folder))), kind));
    }

    // Adds the entries back, keeping whatever was added to PATH in the meantime.
    public static void RestorePathEntry(QuarantineItem item)
    {
        using var key = Quarantine.OpenKey(item.Original, writable: true)
                        ?? throw new IOException("The registry key could not be opened");

        var text = key.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "";
        var kind = text.Length > 0 ? key.GetValueKind("Path") : RegistryValueKind.ExpandString;
        var entries = text.Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();

        foreach (var entry in item.Entries ?? Array.Empty<string>())
        {
            if (!entries.Contains(entry, StringComparer.OrdinalIgnoreCase)) entries.Add(entry);
        }
        key.SetValue("Path", string.Join(";", entries), kind);
    }
}
