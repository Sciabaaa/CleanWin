using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace CleanUninstaller;

// How to run an app's own uninstaller without questions and without windows, so that CleanWin's
// own screen shows the removal. Only well-known ways are used: otherwise it runs normally.
internal static class SilentUninstall
{
    // null: this app cannot be uninstalled without asking.
    public static (string Exe, string Args)? Plan(InstalledProgram p)
    {
        if (ProgramFolders.LauncherName(p).Length > 0) return null;

        // 1. The command the app itself registered for this purpose.
        if (p.QuietCommand.Length > 0)
        {
            var (quietExe, quietArgs) = UninstallRunner.Split(p.QuietCommand);
            if (IsMsiexec(quietExe) && Msi(quietArgs) is { } msi) return (quietExe, msi);
            if (quietExe.Length > 0 && (!Path.IsPathFullyQualified(quietExe) || File.Exists(quietExe)))
                return (quietExe, quietArgs.Replace("/I{", "/X{", StringComparison.OrdinalIgnoreCase));
        }

        var (exe, args) = UninstallRunner.Split(p.UninstallCommand);
        if (exe.Length == 0) return null;
        string name;
        try { name = Path.GetFileName(exe); }
        catch { return null; }

        // 2. Windows Installer: nothing on screen, no restart.
        if (IsMsiexec(exe)) return Msi(args) is { } quiet ? (exe, quiet) : null;

        if (!File.Exists(exe)) return null;

        // 3. Inno Setup.
        if (p.KeyName.EndsWith("_is1", StringComparison.OrdinalIgnoreCase)
            && Regex.IsMatch(name, @"^unins\d{3}\.exe$", RegexOptions.IgnoreCase))
            return (exe, (args + " /VERYSILENT /SUPPRESSMSGBOXES /NORESTART").Trim());

        // 4. NSIS.
        return IsNsis(exe) ? (exe, ("/S " + args).Trim()) : null;
    }

    private static bool IsMsiexec(string exe) =>
        exe.EndsWith("msiexec.exe", StringComparison.OrdinalIgnoreCase)
        || exe.EndsWith("msiexec", StringComparison.OrdinalIgnoreCase);

    private static string? Msi(string args)
    {
        var code = Regex.Match(args, @"\{[0-9A-Fa-f\-]{36}\}");
        return code.Success ? "/X" + code.Value + " /qn /norestart" : null;
    }

    private static bool IsNsis(string exe)
    {
        try
        {
            if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
            using var stream = File.OpenRead(exe);
            var bytes = new byte[(int)Math.Min(stream.Length, 4 * 1024 * 1024)];
            stream.ReadExactly(bytes);
            // Written inside every NSIS program (its manifest and its data header).
            return bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes("Nullsoft")) >= 0;
        }
        catch
        {
            return false;
        }
    }
}
