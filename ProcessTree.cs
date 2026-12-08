using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CleanUninstaller;

// READ-ONLY. Tells whether a started program, or anything it started, is still running.
// Many uninstallers copy themselves elsewhere, start the copy and close at once.
// IsRunning must be called about once a second, to notice the new processes.
internal sealed class ProcessTree
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Entry
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int BasePriority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref Entry entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Process32NextW(IntPtr snapshot, ref Entry entry);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private readonly HashSet<uint> _known = new();

    public ProcessTree(int rootId) => _known.Add((uint)rootId);

    public bool IsRunning()
    {
        var running = new List<(uint Id, uint Parent)>();
        var snapshot = CreateToolhelp32Snapshot(0x2, 0); // all processes
        if (snapshot == new IntPtr(-1)) return true;     // if unsure, assume it is
        try
        {
            var entry = new Entry { Size = (uint)Marshal.SizeOf<Entry>() };
            for (var ok = Process32FirstW(snapshot, ref entry); ok; ok = Process32NextW(snapshot, ref entry))
                running.Add((entry.ProcessId, entry.ParentProcessId));
        }
        finally
        {
            CloseHandle(snapshot);
        }
        if (running.Count == 0) return true;

        bool added;
        do
        {
            added = false;
            foreach (var (id, parent) in running)
                if (_known.Contains(parent) && _known.Add(id)) added = true;
        } while (added);

        return running.Exists(p => _known.Contains(p.Id));
    }
}
