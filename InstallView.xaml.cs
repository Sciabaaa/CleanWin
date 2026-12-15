using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CleanUninstaller;

// One app of the queue of an installation.
public sealed class QueueItem : INotifyPropertyChanged
{
    private string _state = "Waiting", _color = "#555555";

    public GetAppRow App { get; init; } = new();
    public bool Update { get; init; }
    public string State => _state;
    public Brush StateColor => Palette.Brush(_color);

    public void Set(string state, string color)
    {
        _state = state;
        _color = color;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

// One line of the live activity.
public sealed record LogEntry(string Time, string Tag, string Color, string Text);

// The screen that covers the window while apps are installed or updated.
public partial class InstallView : UserControl
{
    // Four measures a second feed the graph; figures, programs and files follow once a second.
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly ObservableCollection<LogEntry> _log = new();
    private readonly List<double> _network = new(), _disk = new(); // the last five seconds
    private FileWatch? _files;
    private int _tick;
    private bool _follow = true;
    private double _announced; // size already written in the log
    private readonly List<QueueItem> _queue = new();
    private readonly Stopwatch _total = new(), _appTime = new();
    private readonly InstallerWatch _watch = new();
    private QueueItem? _now;
    private InstallTracker? _tracker;
    private DiskMeter? _meter;
    private long _lastNetwork;
    private DateTime _lastSample;
    private double _peak;
    private bool _finished;

    // True while the screen shows an uninstall.
    public bool Removing { get; private set; }
    private readonly Dictionary<string, GetAppRow> _removal = new(StringComparer.OrdinalIgnoreCase);
    private bool _gone; // the app has left Windows' list: now the leftovers are searched
    private int _removedFiles;

    // What the buttons ask for.
    public event Action? StopAfterAsked;
    public event Action? ForceStopAsked;

    public InstallView()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => Sample();
        DownloadTrack.SizeChanged += (_, _) => ShowProgress();
        InstallTrack.SizeChanged += (_, _) => ShowProgress();
        LogList.ItemsSource = _log;
    }

    // ---------- What the installer tells ----------

    public void Begin(IEnumerable<(GetAppRow App, bool Update)> apps)
    {
        Removing = false;
        ShowKind();
        _queue.Clear();
        _queue.AddRange(apps.Select(a => new QueueItem { App = a.App, Update = a.Update }));
        _network.Clear();
        _disk.Clear();
        _log.Clear();
        _follow = true;
        _tick = 0;
        _files?.Dispose();
        _files = new FileWatch(new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), "WinGet"),
        });
        _peak = 0;
        _finished = false;
        _now = null;
        _tracker = null;
        _meter?.Dispose();
        _meter = new DiskMeter();
        _lastNetwork = InstallTracker.NetworkBytes();
        _lastSample = DateTime.UtcNow;
        CopyLogButton.Content = "Copy log";
        _total.Restart();
        _appTime.Reset();
        _watch.Reset();
        AppTime.Visibility = Visibility.Visible;
        AppClock.Text = TotalClock.Text = "00:00";
        Hint.Visibility = Visibility.Collapsed;
        ActivityText.Text = "RUNNING NOW";
        ProcessList.ItemsSource = null;
        Graph.Start();

        CloseButton.Visibility = Visibility.Collapsed;
        StopButton.Visibility = ForceButton.Visibility = HideButton.Visibility = Visibility.Visible;
        StopButton.IsEnabled = true;
        StopButton.Content = "Stop after this app";
        NetworkText.Text = PeakText.Text = DiskText.Text = "—";

        Full.Visibility = Visibility.Visible;
        Mini.Visibility = Visibility.Collapsed;
        HideButton.Focus();
        _timer.Start();
        ShowQueue();
    }

    public void Start(GetAppRow app)
    {
        _now = _queue.FirstOrDefault(q => q.App == app);
        if (_now is null) return;
        _gone = false;
        _tracker = Removing ? null : new InstallTracker(app.Id);
        _now.Set(_now.Update ? "Updating" : "Installing", "#0A5A9C");

        var at = _queue.IndexOf(_now) + 1;
        Kicker.Text = (Removing ? "UNINSTALLING" : _now.Update ? "UPDATING" : "INSTALLING")
            + (_queue.Count > 1 ? "  ·  " + at + " OF " + _queue.Count : "");
        Title.Text = app.Name;
        Maker.Text = app.Publisher;
        AboutText.Text = app.About;
        IdText.Text = app.Id;
        FromText.Text = app.Host.Length > 0 ? app.Host : "—";
        VersionText.Text = _now.Update ? app.Installed + " → " + app.Available : app.Offered.Length > 0 ? app.Offered : "Latest";
        LeftText.Text = "—";
        _appTime.Restart();
        _watch.Wake();
        _removedFiles += _files?.Removed ?? 0;
        _files?.ResetCount();
        _announced = 0;
        AppClock.Text = "00:00";
        ActivityText.Text = "RUNNING NOW";
        Hint.Visibility = Visibility.Collapsed;
        Log("APP", "#FFFFFF", (Removing ? "Uninstalling " : _now.Update ? "Updating " : "Installing ") + app.Name
            + (Removing ? "" : "  ·  " + app.Id)
            + (_queue.Count > 1 ? "  ·  " + at + " of " + _queue.Count : ""));

        LetterText.Text = app.Initial;
        Logo.Source = Watermark.Source = app.Icon;
        Letter.Visibility = app.LetterVisibility;
        var color = Accent(app.Icon as BitmapSource);
        Banner.Fill = new LinearGradientBrush(color, Color.FromRgb(5, 5, 5), new Point(0, 0), new Point(0.75, 1));

        ShowQueue();
        ShowProgress();
    }

    // ---------- Removals ----------

    public void BeginRemoval(IEnumerable<InstalledProgram> apps)
    {
        _removal.Clear();
        var rows = apps.Select(p =>
        {
            var row = new GetAppRow
            {
                Id = p.Id, Name = p.Name, Publisher = p.Publisher,
                Description = "Removed with its own uninstaller, without its windows where it allows that.",
            };
            row.LocalIcon = p.Icon;
            _removal[p.Id] = row;
            return (row, false);
        }).ToList();
        Begin(rows);
        Removing = true;
        ShowKind();
    }

    // silent: false when the uninstaller has windows of its own.
    public void StartRemoval(InstalledProgram p, bool silent, string command)
    {
        if (!_removal.TryGetValue(p.Id, out var row)) return;
        Start(row);
        _now?.Set("Uninstalling", "#0A5A9C");
        VersionText.Text = p.Version.Length > 0 ? p.Version : "—";
        IdText.Text = command;
        FromText.Text = silent ? "Silent: no windows" : "Its own window";
        LeftText.Text = p.SizeText;
        AboutText.Text = silent
            ? "Removed with its own uninstaller, without opening any window."
            : "This uninstaller has no silent way: answer it in its own window.";
        Log("RUN", "#7CC0FF", command);
        ShowQueue();
        ShowProgress();
    }

    // The uninstaller has done its part.
    public void Removed(InstalledProgram p)
    {
        if (!Removing || _now is null || _now.App.Id != p.Id || _gone) return;
        _gone = true;
        ShowActivity();
        Log("DONE", "#5CD66F", p.Name + " left the list of installed apps  ·  searching for leftovers");
        ShowProgress();
    }

    public void DoneRemoval(InstalledProgram p, bool removed, string why)
    {
        if (!_removal.TryGetValue(p.Id, out var row)) return;
        Done(row, removed ? "Removed" : why.Length > 0 ? why : "Not removed", !removed);
    }

    // Several apps: every uninstaller has finished, the last searches have not.
    public void SearchingLeftovers()
    {
        if (!Removing) return;
        _now = null;
        _appTime.Stop();
        Kicker.Text = "SEARCHING FOR LEFTOVERS";
        DownloadLabel.Text = "Uninstallers finished";
        DownloadAmount.Text = "";
        InstallLabel.Text = "Leftovers";
        InstallAmount.Text = "searching";
        MiniText.Text = "Searching for leftovers";
        Fill(DownloadFill, DownloadTrack, 1);
        Move(InstallFill, InstallTrack);
        Fill(MiniFill, MiniTrack, 1);
        StopButton.Visibility = ForceButton.Visibility = Visibility.Collapsed;
        Hint.Visibility = Visibility.Collapsed;
        ShowQueue();
    }

    // Closes the screen: what comes next (the leftovers, a question) has its own window.
    public void Dismiss()
    {
        if (!Removing) return;
        Removing = false;
        _timer.Stop();
        _meter?.Dispose();
        _meter = null;
        _files?.Dispose();
        _files = null;
        Graph.Stop();
        _total.Stop();
        _appTime.Stop();
        _now = null;
        Full.Visibility = Mini.Visibility = Visibility.Collapsed;
    }

    // What is on screen differs between installing and uninstalling.
    private void ShowKind()
    {
        var install = Removing ? Visibility.Collapsed : Visibility.Visible;
        NetworkStat.Visibility = PeakStat.Visibility = install;
        FilesStat.Visibility = Removing ? Visibility.Visible : Visibility.Collapsed;
        FilesText.Text = "0";
        _removedFiles = 0;
        Graph.ShowNetwork = !Removing;
        Label1.Text = "Version";
        Label2.Text = Removing ? "Command" : "winget ID";
        Label3.Text = Removing ? "Method" : "Downloaded from";
        Label4.Text = Removing ? "Size" : "Download left";
        StopButton.Content = Removing ? (_queue.Count > 1 ? "Stop all" : "Stop waiting") : "Stop after this app";
        ForceButton.Content = Removing ? "Skip this one" : "Force stop";
        ForceButton.Visibility = !Removing || _queue.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    // Something CleanWin itself wants to say in the activity list.
    public void Note(string text) => Log("CLEANWIN", "#F2C94C", text);

    // A message of winget.
    public async void Line(string line)
    {
        var tracker = _tracker;
        if (tracker is null || _finished) return;
        var text = InstallTracker.Clean(line);
        if (text.Length > 0) Log("WINGET", "#7CC0FF", text);
        var before = tracker.Phase;
        var url = tracker.Line(line, InstallTracker.NetworkBytes());
        if (before == InstallPhase.Downloading && tracker.Phase == InstallPhase.Installing)
            Log("DOWNLOAD", "#3BA3FF", "Complete" + (tracker.Total > 0 ? "  ·  " + InstallTracker.Size(tracker.Total) : ""));
        if (tracker.Version.Length > 0 && _now is { Update: false }) VersionText.Text = tracker.Version;
        ShowProgress();
        if (url is null) return;

        if (Uri.TryCreate(url, UriKind.Absolute, out var address)) FromText.Text = address.Host;
        var size = await InstallTracker.SizeAsync(url);
        if (tracker != _tracker || tracker.Url != url) return; // another app, or another file
        tracker.Total = size;
        if (size > 0 && _announced != size)
        {
            _announced = size;
            Log("DOWNLOAD", "#3BA3FF", InstallTracker.Size(size) + " to download from " + FromText.Text);
        }
        ShowProgress();
    }

    public void Done(GetAppRow app, string result, bool failed)
    {
        var item = _queue.FirstOrDefault(q => q.App == app);
        if (item is null) return;
        if (item == _now)
        {
            ShowActivity();
            if (_files is { } files && files.Written + files.Removed > 0)
                Log("FILES", "#8E8E99", files.Written.ToString("N0") + " written, " + files.Removed.ToString("N0") + " removed");
        }
        Log(failed ? "PROBLEM" : "DONE", failed ? "#FF7B72" : "#5CD66F", app.Name + "  ·  " + result
            + (item == _now ? "  ·  " + InstallTracker.Clock(_appTime.Elapsed) : ""));
        if (item == _now)
        {
            _appTime.Stop();
            AppClock.Text = InstallTracker.Clock(_appTime.Elapsed);
            result += " · " + InstallTracker.Clock(_appTime.Elapsed);
        }
        item.Set(result, failed ? Palette.Red : Palette.Green);
        ShowQueue();
    }

    public void Stopping()
    {
        StopButton.IsEnabled = false;
        StopButton.Content = "Stopping after this app";
    }

    public void Finish(string title, string summary)
    {
        _finished = true;
        _timer.Stop();
        _meter?.Dispose();
        _meter = null;
        _files?.Dispose();
        _files = null;
        Graph.Stop();
        ProcessList.ItemsSource = null;
        _now = null;
        _tracker = null;

        // Nothing stays "Waiting" if the job broke off.
        foreach (var item in _queue.Where(q => q.State is "Waiting" or "Installing" or "Updating"))
            item.Set("Not done", Palette.Red);

        _total.Stop();
        _appTime.Stop();
        var time = "Total time " + InstallTracker.Clock(_total.Elapsed);
        TotalClock.Text = InstallTracker.Clock(_total.Elapsed);
        AppTime.Visibility = Visibility.Collapsed;
        Hint.Visibility = Visibility.Collapsed;
        ActivityText.Text = "RUNNING NOW";

        Kicker.Text = "FINISHED";
        Title.Text = title;
        Maker.Text = summary.Split('\n')[0].TrimEnd(':');
        foreach (var line in summary.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            Log("SUMMARY", "#FFFFFF", line);
        Log("SUMMARY", "#FFFFFF", time);
        NetworkText.Text = DiskText.Text = "—";
        LeftText.Text = "—";
        DownloadLabel.Text = DownloadAmount.Text = InstallAmount.Text = "";
        InstallLabel.Text = "Complete";
        Fill(DownloadFill, DownloadTrack, 1);
        Fill(InstallFill, InstallTrack, 1);

        StopButton.Visibility = ForceButton.Visibility = HideButton.Visibility = Visibility.Collapsed;
        CloseButton.Visibility = Visibility.Visible;
        // The result is shown even if the screen was hidden.
        Mini.Visibility = Visibility.Collapsed;
        Full.Visibility = Visibility.Visible;
        CloseButton.Focus();
        ShowQueue();
    }

    // ---------- Showing ----------

    private void ShowQueue()
    {
        var next = _queue.Where(q => q.State == "Waiting" && q != _now).ToList();
        var done = _queue.Where(q => q.State != "Waiting" && q != _now).ToList();
        NextTitle.Text = "Up next (" + next.Count + ")";
        NextEmpty.Visibility = next.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        NextList.ItemsSource = next;
        DoneTitle.Text = "Completed (" + done.Count + ")";
        DoneTitle.Visibility = done.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        DoneList.ItemsSource = done;
    }

    private void ShowProgress()
    {
        if (Removing)
        {
            if (_now is null) return;
            DownloadLabel.Text = _gone ? "Uninstalled" : "Uninstalling";
            DownloadAmount.Text = _gone ? "" : "in progress";
            InstallLabel.Text = "Leftovers";
            InstallAmount.Text = _gone ? "searching" : "waiting";
            if (_gone) Fill(DownloadFill, DownloadTrack, 1); else Move(DownloadFill, DownloadTrack);
            if (_gone) Move(InstallFill, InstallTrack); else Fill(InstallFill, InstallTrack, 0);
            MiniText.Text = "Uninstalling " + _now.App.Name;
            MiniAmount.Text = InstallTracker.Clock(_total.Elapsed);
            if (_gone) Fill(MiniFill, MiniTrack, 1); else Move(MiniFill, MiniTrack);
            return;
        }
        if (_finished)
        {
            Fill(DownloadFill, DownloadTrack, 1);
            Fill(InstallFill, InstallTrack, 1);
            return;
        }
        var t = _tracker;
        if (t is null) return;

        var downloading = t.Phase == InstallPhase.Downloading;
        var installing = t.Phase == InstallPhase.Installing;
        var share = t.Total > 0 ? Math.Min(1, (double)t.Downloaded / t.Total) : 0;

        DownloadLabel.Text = downloading ? "Downloading" : installing ? "Downloaded" : "Preparing";
        DownloadAmount.Text = t.Total > 0
            ? InstallTracker.Size(t.Downloaded) + " / " + InstallTracker.Size(t.Total)
            : t.Downloaded > 0 ? InstallTracker.Size(t.Downloaded) : "";
        InstallLabel.Text = installing ? (_now is { Update: true } ? "Updating files" : "Installing files") : "Install";
        // Installers do not say how far they are: a moving bar, no invented percentage.
        InstallAmount.Text = installing ? "in progress" : "waiting";

        if (installing) Fill(DownloadFill, DownloadTrack, 1);
        else if (downloading && t.Total > 0) Fill(DownloadFill, DownloadTrack, share);
        else Move(DownloadFill, DownloadTrack);
        if (installing) Move(InstallFill, InstallTrack);
        else Fill(InstallFill, InstallTrack, 0);

        MiniText.Text = (_now is { Update: true } ? "Updating " : "Installing ") + _now?.App.Name;
        MiniAmount.Text = (downloading && t.Total > 0 ? (int)(share * 100) + "%  ·  " : "")
            + InstallTracker.Clock(_total.Elapsed);
        if (downloading && t.Total > 0) Fill(MiniFill, MiniTrack, share);
        else Move(MiniFill, MiniTrack);
    }

    private static void Fill(Border fill, Border track, double share)
    {
        if (fill.RenderTransform is TranslateTransform moving) moving.BeginAnimation(TranslateTransform.XProperty, null);
        fill.RenderTransform = null;
        fill.Tag = null;
        // It glides to the new value instead of jumping.
        fill.BeginAnimation(WidthProperty, new DoubleAnimation(fill.ActualWidth,
            Math.Max(0, track.ActualWidth * share), TimeSpan.FromMilliseconds(250)));
    }

    // A piece of bar that runs along the track, when there is no figure to show.
    private static void Move(Border fill, Border track)
    {
        var width = track.ActualWidth;
        if (width <= 0 || Equals(fill.Tag, width)) return; // already running
        fill.Tag = width;
        fill.BeginAnimation(WidthProperty, null);
        fill.Width = width * 0.3;
        var shift = new TranslateTransform();
        fill.RenderTransform = shift;
        shift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-width * 0.3, width, TimeSpan.FromSeconds(1.5)) { RepeatBehavior = RepeatBehavior.Forever });
    }

    private void Sample()
    {
        var now = DateTime.UtcNow;
        var seconds = Math.Max(0.05, (now - _lastSample).TotalSeconds);
        var total = InstallTracker.NetworkBytes();
        var speed = Math.Max(0, total - _lastNetwork) / seconds;
        _lastNetwork = total;
        _lastSample = now;
        var disk = _meter?.Read() ?? -1;

        Graph.Add(speed, Math.Max(0, disk));
        Keep(_network, speed);
        Keep(_disk, Math.Max(0, disk));
        _tracker?.Sample(_tracker.FileBytes(), total);
        ShowProgress();
        if (++_tick % 4 != 0) return;

        // The figures are the average of the last second.
        var lastSecond = _network.Skip(Math.Max(0, _network.Count - 4)).Average();
        _peak = Math.Max(_peak, lastSecond);
        NetworkText.Text = InstallTracker.Size(lastSecond) + "/s";
        PeakText.Text = InstallTracker.Size(_peak) + "/s";
        DiskText.Text = disk < 0 ? "—" : InstallTracker.Size(_disk.Skip(Math.Max(0, _disk.Count - 4)).Average()) + "/s";

        if (_tracker is { } t)
        {
            var recent = _network.Average();
            LeftText.Text = t.Phase == InstallPhase.Downloading && t.Total > t.Downloaded && recent > 10_000
                ? "about " + InstallTracker.Time(TimeSpan.FromSeconds(Math.Ceiling((t.Total - t.Downloaded) / recent)))
                : t.Phase == InstallPhase.Installing ? "Done" : "—";
        }
        ShowActivity();
        AppClock.Text = InstallTracker.Clock(_appTime.Elapsed);
        TotalClock.Text = InstallTracker.Clock(_total.Elapsed);
    }

    // The programs at work and the files that changed.
    private void ShowActivity()
    {
        if (_now is null || !_appTime.IsRunning) return;

        foreach (var happened in _watch.Sample()) Log("PROCESS", "#C9A7FF", happened);
        ProcessList.ItemsSource = _watch.Rows;

        if (_files is not null)
        {
            var (lines, more) = _files.Take();
            foreach (var line in lines) Log("FILE", "#8E8E99", line);
            if (more > 0) Log("FILE", "#8E8E99", "…and " + more.ToString("N0") + " more changes");
            if (Removing) FilesText.Text = (_removedFiles + _files.Removed).ToString("N0");
        }

        var installing = Removing ? !_gone : _tracker?.Phase == InstallPhase.Installing;
        if (!installing) _watch.Wake();
        var quiet = _watch.Quiet;
        ActivityText.Text = "RUNNING NOW" + (installing && quiet.TotalSeconds >= 10
            ? "  ·  no activity for " + InstallTracker.Time(quiet) : "");
        Hint.Visibility = installing && quiet.TotalSeconds >= 90 ? Visibility.Visible : Visibility.Collapsed;
        HintText.Text = Removing
            ? "The uninstaller seems to be waiting. Look for its window, or close " + _now?.App.Name + " if it is open."
            : "The installer seems to be waiting. Close " + _now?.App.Name + " if it is open, and look for "
            + "its window behind CleanWin. Large apps can take 15 minutes. \"Force stop\" can leave the app broken.";
    }

    private static void Keep(List<double> values, double value)
    {
        values.Add(value);
        if (values.Count > 20) values.RemoveAt(0);
    }

    // ---------- The live activity ----------

    private void Log(string tag, string color, string text)
    {
        _log.Add(new LogEntry(InstallTracker.Clock(_total.Elapsed), tag, color, text));
        if (_log.Count > 1500) _log.RemoveAt(0);
    }

    // The list follows the newest line, unless the user has scrolled up to read.
    private void Log_Scrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource is not ScrollViewer viewer) return;
        if (e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0)
            _follow = viewer.VerticalOffset >= viewer.ScrollableHeight - 1;
        else if (_follow)
            viewer.ScrollToEnd();
    }

    private void CopyLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(string.Join(Environment.NewLine, _log.Select(l => l.Time + "  " + l.Tag + "  " + l.Text)));
            CopyLogButton.Content = "Copied";
        }
        catch (COMException)
        {
            CopyLogButton.Content = "Clipboard is busy, try again";
        }
    }

    // The color of the banner: the average of the colorful part of the logo.
    private static Color Accent(BitmapSource? logo)
    {
        var plain = Color.FromRgb(58, 62, 78);
        if (logo is null) return plain;
        var image = new FormatConvertedBitmap(logo, PixelFormats.Bgra32, null, 0);
        int width = image.PixelWidth, height = image.PixelHeight;
        var pixels = new byte[width * height * 4];
        image.CopyPixels(pixels, width * 4, 0);

        double r = 0, g = 0, b = 0, weight = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 128) continue;
            int blue = pixels[i], green = pixels[i + 1], red = pixels[i + 2];
            double colorful = Math.Max(red, Math.Max(green, blue)) - Math.Min(red, Math.Min(green, blue));
            r += red * colorful;
            g += green * colorful;
            b += blue * colorful;
            weight += colorful;
        }
        if (weight < 2000) return plain; // black and white logos

        r /= weight;
        g /= weight;
        b /= weight;
        var scale = 135 / Math.Max(1, Math.Max(r, Math.Max(g, b))); // dark enough for white text
        return Color.FromRgb((byte)(r * scale), (byte)(g * scale), (byte)(b * scale));
    }

    // ---------- Buttons ----------

    private void Hide_Click(object sender, RoutedEventArgs e)
    {
        Full.Visibility = Visibility.Collapsed;
        Mini.Visibility = Visibility.Visible;
        ShowProgress();
    }

    private void Mini_Click(object sender, RoutedEventArgs e)
    {
        Mini.Visibility = Visibility.Collapsed;
        Full.Visibility = Visibility.Visible;
        HideButton.Focus();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Full.Visibility = Visibility.Collapsed;

    private void StopAfter_Click(object sender, RoutedEventArgs e) => StopAfterAsked?.Invoke();

    private void Force_Click(object sender, RoutedEventArgs e) => ForceStopAsked?.Invoke();
}
