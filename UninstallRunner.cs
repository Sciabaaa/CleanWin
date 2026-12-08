using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CleanUninstaller;

// Starts the program's OWN official uninstaller. Nothing is deleted here.
public static class UninstallRunner
{
    // Splits a registry UninstallString into the executable and its arguments.
    internal static (string Exe, string Args) Split(string? command)
    {
        var c = (command ?? "").Trim();
        if (c.Length == 0) return ("", "");

        if (c[0] == '"')
        {
            var end = c.IndexOf('"', 1);
            if (end > 0)
                return (Environment.ExpandEnvironmentVariables(c.Substring(1, end - 1)), c.Substring(end + 1).Trim());
            return (Environment.ExpandEnvironmentVariables(c.Trim('"')), "");
        }

        var expanded = Environment.ExpandEnvironmentVariables(c);
        if (File.Exists(expanded)) return (expanded, "");

        var idx = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (idx > 0)
            return (Environment.ExpandEnvironmentVariables(c.Substring(0, idx + 4)), c.Substring(idx + 4).Trim());

        var sp = c.IndexOf(' ');
        return sp > 0 ? (c.Substring(0, sp), c.Substring(sp + 1).Trim()) : (c, "");
    }

    // Returns the started process (may be null: some launches give no handle).
    // If it could not start, returns null and a non-empty error text.
    public static Process? Start(InstalledProgram p, bool expert, bool silent, out string error)
    {
        error = "";

        // Safety net: the interface already blocks this, but the rule must hold here too.
        if (p.IsProtected && !expert)
        {
            error = p.ProtectionReason;
            return null;
        }

        // Some launchers register only a link such as "steam://uninstall/123".
        var command = p.UninstallCommand.Trim().Trim('"');
        var isLink = Regex.IsMatch(command, @"^[a-z][a-z0-9+.\-]+://", RegexOptions.IgnoreCase);

        var quiet = silent ? SilentUninstall.Plan(p) : null;
        var (exe, args) = quiet ?? (isLink ? (command, "") : Split(p.UninstallCommand));
        if (exe.Length == 0)
        {
            error = "This app has no uninstall command registered.";
            return null;
        }

        var fileName = Path.GetFileName(exe);
        var isMsi = fileName.Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase)
                    || fileName.Equals("msiexec", StringComparison.OrdinalIgnoreCase);

        if (!isLink && !isMsi && Path.IsPathFullyQualified(exe) && !File.Exists(exe))
        {
            error = "The uninstaller file was not found: " + exe;
            return null;
        }

        // Some MSI entries use /I (install/modify) instead of /X (uninstall).
        if (isMsi)
        {
            args = args.Replace("/I{", "/X{", StringComparison.OrdinalIgnoreCase);
        }

        try
        {
            var info = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                UseShellExecute = true, // lets Windows show the administrator prompt if the uninstaller needs it
            };

            var dir = isMsi || isLink ? null : Path.GetDirectoryName(exe);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) info.WorkingDirectory = dir;

            return Process.Start(info);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            error = "The administrator prompt was cancelled, so the uninstaller did not start.";
            return null;
        }
        catch (Exception ex)
        {
            error = "Could not start the uninstaller: " + ex.Message;
            return null;
        }
    }

    // Read-only: is the program still registered in the Uninstall list?
    public static bool EntryExists(InstalledProgram p)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(p.Hive, p.View);
            using var key = baseKey.OpenSubKey(ProgramScanner.UninstallPath + @"\" + p.KeyName);
            // A key emptied of its name no longer counts as an installed program.
            return !string.IsNullOrWhiteSpace(key?.GetValue("DisplayName") as string);
        }
        catch
        {
            return true; // if unsure, assume it is still there
        }
    }
}
