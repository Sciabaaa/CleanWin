using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CleanUninstaller;

// How much of the PC the file search covers and how much power it may use (Settings > File search).
// StartDelaySeconds: -1 = only when the page is opened. RefreshMinutes: 0 = only with the refresh button.
internal sealed record SearchProfile(string Name, int IndexThreads, int SearchThreads, int MaxResults,
                                     bool WholePc, bool SkipSystemFolders, bool SkipNoisyFolders,
                                     bool LowPriority, int StartDelaySeconds, int RefreshMinutes)
{
    public static SearchProfile For(string name)
    {
        var cores = Math.Max(2, Environment.ProcessorCount);
        var half = Math.Max(2, cores / 2);
        return name switch
        {
            "Light" => new SearchProfile("Light", 1, 1, 100, false, true, true, true, -1, 0),
            "Heavy" => new SearchProfile("Heavy", cores, cores, 1000, true, false, false, false, 0, 10),
            _ => new SearchProfile("Medium", half, half, 300, true, true, false, true, 15, 30),
        };
    }
}

// Names found in one part of the disk. Every entry lies below Root; Parents points to the
// folder that holds it (inside this chunk), -1 meaning Root itself.
internal sealed class IndexChunk
{
    public required string Root { get; init; }
    public required string[] Names { get; init; }
    public required int[] Parents { get; init; }
    public required byte[] Kinds { get; init; }  // 1 = folder, 0 = file
    public required byte[] Depths { get; init; }
}

// READ-ONLY. A list of the names of all files and folders, kept in memory, so that a search is instant.
// Only names are read: file contents are never opened. Links to other folders are listed, not followed.
internal sealed class FileIndex
{
    private const int SplitLevel = 4; // folders deeper than this become separate jobs for the worker threads

    private static readonly HashSet<string> SystemNames = new(StringComparer.OrdinalIgnoreCase)
        { "$Recycle.Bin", "System Volume Information", "$WinREAgent", "Recovery", "Config.Msi" };

    private static readonly HashSet<string> NoisyNames = new(StringComparer.OrdinalIgnoreCase)
        { "node_modules", ".git", "__pycache__", ".gradle", "GPUCache", "Code Cache", "Cache", "CacheStorage" };

    private static readonly EnumerationOptions ListOptions = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
        AttributesToSkip = 0, // hidden and system items are searched too
    };

    private readonly SearchProfile _profile;
    private readonly HashSet<string> _systemPaths;
    private readonly ConcurrentQueue<IndexChunk> _chunks = new();
    private readonly ConcurrentQueue<(string Dir, int Depth)> _jobs = new();
    private volatile bool _cancelled;
    private long _count;
    private long _finishedTicks;

    public FileIndex(SearchProfile profile)
    {
        _profile = profile;
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        _systemPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Path.Combine(windows, "WinSxS"), Path.Combine(windows, "Installer"),
            Path.Combine(windows, "servicing"), Path.Combine(windows, "assembly"),
            Path.Combine(windows, "SoftwareDistribution"), Path.Combine(windows, "Logs"),
        };
    }

    public long Count => Interlocked.Read(ref _count);
    public bool IsDone => Interlocked.Read(ref _finishedTicks) != 0;

    public DateTime? Finished
    {
        get
        {
            var ticks = Interlocked.Read(ref _finishedTicks);
            return ticks == 0 ? null : new DateTime(ticks);
        }
    }

    // Raised from a background thread when the whole index is ready. Not raised after Cancel.
    public event Action? Completed;

    public void Cancel() => _cancelled = true;

    public void Start()
    {
        var thread = new Thread(Run) { IsBackground = true, Name = "File index", Priority = Priority() };
        thread.Start();
    }

    private ThreadPriority Priority() => _profile.LowPriority ? ThreadPriority.BelowNormal : ThreadPriority.Normal;

    // ---------- Building ----------

    private void Run()
    {
        try
        {
            foreach (var root in Roots()) Plan(root, 0);

            var workers = new List<Thread>();
            for (var i = 1; i < _profile.IndexThreads; i++)
            {
                var worker = new Thread(Work) { IsBackground = true, Name = "File index worker", Priority = Priority() };
                worker.Start();
                workers.Add(worker);
            }
            Work();
            foreach (var worker in workers) worker.Join();
        }
        catch
        {
            // An index that could not be finished is still usable: it holds what was read.
        }
        if (_cancelled) return;
        Interlocked.Exchange(ref _finishedTicks, DateTime.Now.Ticks);
        Completed?.Invoke();
    }

    private IEnumerable<string> Roots()
    {
        if (!_profile.WholePc)
        {
            return new[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                }
                .Where(p => p.Length > 0 && Directory.Exists(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        var drives = new List<string>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType == DriveType.Fixed && drive.IsReady) drives.Add(drive.RootDirectory.FullName);
            }
            catch
            {
                // a drive that does not answer is left out
            }
        }
        return drives;
    }

    // The top folders are listed one level at a time; below SplitLevel each folder is a job for a worker.
    private void Plan(string dir, int level)
    {
        if (_cancelled) return;

        var subfolders = new List<string>();
        _chunks.Enqueue(Crawl(dir, level, recurse: false, subfolders));
        foreach (var sub in subfolders)
        {
            if (level + 1 >= SplitLevel) _jobs.Enqueue((sub, level + 1));
            else Plan(sub, level + 1);
        }
    }

    private void Work()
    {
        while (!_cancelled && _jobs.TryDequeue(out var job))
            _chunks.Enqueue(Crawl(job.Dir, job.Depth, recurse: true, null));
    }

    // recurse = false: only what is directly inside root, and the folders to enter later go in subfolders.
    private IndexChunk Crawl(string root, int baseDepth, bool recurse, List<string>? subfolders)
    {
        var names = new List<string>();
        var parents = new List<int>();
        var kinds = new List<byte>();
        var depths = new List<byte>();
        var pending = new Stack<(string Dir, int Index, int Depth)>();
        pending.Push((root, -1, baseDepth));

        while (pending.Count > 0 && !_cancelled)
        {
            var (dir, parent, depth) = pending.Pop();
            try
            {
                foreach (var (name, isDir, isLink) in Entries(dir))
                {
                    var index = names.Count;
                    names.Add(name);
                    parents.Add(parent);
                    kinds.Add(isDir ? (byte)1 : (byte)0);
                    depths.Add((byte)Math.Min(depth + 1, 255));

                    if (!isDir || isLink || !ShouldEnter(dir, name)) continue;
                    var path = Path.Combine(dir, name);
                    if (recurse) pending.Push((path, index, depth + 1));
                    else subfolders?.Add(path);
                }
            }
            catch
            {
                // a folder that cannot be read is skipped
            }
        }

        Interlocked.Add(ref _count, names.Count);
        return new IndexChunk
        {
            Root = root,
            Names = names.ToArray(),
            Parents = parents.ToArray(),
            Kinds = kinds.ToArray(),
            Depths = depths.ToArray(),
        };
    }

    private static IEnumerable<(string Name, bool IsDir, bool IsLink)> Entries(string dir) =>
        new FileSystemEnumerable<(string Name, bool IsDir, bool IsLink)>(dir,
            (ref FileSystemEntry e) => (e.FileName.ToString(), e.IsDirectory,
                                        (e.Attributes & FileAttributes.ReparsePoint) != 0),
            ListOptions);

    private bool ShouldEnter(string parent, string name)
    {
        if (_profile.SkipNoisyFolders && NoisyNames.Contains(name)) return false;
        if (!_profile.SkipSystemFolders) return true;
        return !SystemNames.Contains(name) && !_systemPaths.Contains(Path.Combine(parent, name));
    }

    // ---------- Searching ----------

    public static string[] Tokens(string query) =>
        query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // null: the search was cancelled. Otherwise the best matches, best first.
    public List<(IndexChunk Chunk, int Index, int Score)>? Search(string[] tokens, int max, CancellationToken ct)
    {
        var merged = new List<(IndexChunk Chunk, int Index, int Score)>();
        var gate = new object();
        try
        {
            Parallel.ForEach(_chunks.ToArray(),
                new ParallelOptions { MaxDegreeOfParallelism = _profile.SearchThreads, CancellationToken = ct },
                () => new PriorityQueue<(IndexChunk Chunk, int Index), int>(),
                (chunk, _, best) =>
                {
                    ScanChunk(chunk, tokens, max, best, ct);
                    return best;
                },
                best =>
                {
                    lock (gate)
                    {
                        while (best.TryDequeue(out var item, out var score))
                            merged.Add((item.Chunk, item.Index, score));
                    }
                });
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (AggregateException) when (ct.IsCancellationRequested)
        {
            return null;
        }

        merged.Sort((a, b) => b.Score.CompareTo(a.Score));
        if (merged.Count > max) merged.RemoveRange(max, merged.Count - max);
        return merged;
    }

    private static void ScanChunk(IndexChunk chunk, string[] tokens, int max,
                                  PriorityQueue<(IndexChunk Chunk, int Index), int> best, CancellationToken ct)
    {
        var names = chunk.Names;
        for (var i = 0; i < names.Length; i++)
        {
            if ((i & 8191) == 0) ct.ThrowIfCancellationRequested();

            var score = Score(names[i], tokens, chunk.Kinds[i] == 1, chunk.Depths[i]);
            if (score <= 0) continue;

            if (best.Count < max)
            {
                best.Enqueue((chunk, i), score);
            }
            else if (best.TryPeek(out _, out var lowest) && score > lowest)
            {
                best.Dequeue();
                best.Enqueue((chunk, i), score);
            }
        }
    }

    // 0 = no match. Every word typed must appear in the name. The first word decides the rank:
    // the exact name, then names that start with it, then words inside the name, then anywhere.
    // Folders, programs, short names and places near the top of the disk rank higher.
    internal static int Score(string name, string[] tokens, bool isFolder, int depth)
    {
        var first = tokens[0];
        var at = name.IndexOf(first, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return 0;
        for (var t = 1; t < tokens.Length; t++)
            if (name.IndexOf(tokens[t], StringComparison.OrdinalIgnoreCase) < 0) return 0;

        var dot = name.LastIndexOf('.');
        var stem = dot > 0 ? name.Substring(0, dot) : name;

        int score;
        if (tokens.Length == 1 && (string.Equals(stem, first, StringComparison.OrdinalIgnoreCase)
                                   || string.Equals(name, first, StringComparison.OrdinalIgnoreCase))) score = 1000;
        else if (at == 0) score = 800;
        else if (StartsWord(name, at)) score = 600;
        else score = 300;

        if (isFolder) score += 40;
        else if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                 || name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) score += 30;

        score -= Math.Min(depth, 15) * 4;
        score -= Math.Min(Math.Max(name.Length - first.Length, 0), 60) / 2;
        return Math.Max(score, 1);
    }

    private static bool StartsWord(string name, int at)
    {
        var before = name[at - 1];
        return !char.IsLetterOrDigit(before) || (char.IsLower(before) && char.IsUpper(name[at]));
    }

    public static string PathOf(IndexChunk chunk, int index)
    {
        var parts = new List<string>();
        for (var i = index; i >= 0; i = chunk.Parents[i]) parts.Add(chunk.Names[i]);
        parts.Reverse();
        return Path.Combine(chunk.Root, string.Join('\\', parts));
    }
}
