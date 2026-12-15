using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace CleanUninstaller;

// The last minute of network and disk, scrolling without jumps: redrawn at every frame, with
// the time of each measure deciding where it is.
public sealed class SpeedGraph : FrameworkElement
{
    private const double Seconds = 60;
    private const double Delay = 0.3; // a new measure comes in from beyond the right edge
    private const double Floor = 1024 * 1024; // below 1 MB/s the scale does not grow

    private readonly List<(double Time, double Network, double Disk)> _points = new();
    private readonly Queue<(double Network, double Disk)> _recent = new();
    private readonly Stopwatch _clock = new();
    private double _networkTop = Floor, _diskTop = Floor, _stoppedAt;
    private bool _running;

    // False while uninstalling: only the disk matters then.
    public bool ShowNetwork { get; set; } = true;

    public void Start()
    {
        Stop();
        _points.Clear();
        _recent.Clear();
        _networkTop = _diskTop = Floor;
        _clock.Restart();
        _running = true;
        CompositionTarget.Rendering += Frame;
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        _stoppedAt = _clock.Elapsed.TotalSeconds;
        CompositionTarget.Rendering -= Frame;
        InvalidateVisual();
    }

    // Each point is the average of the last second, so that the curve does not tremble.
    public void Add(double network, double disk)
    {
        _recent.Enqueue((network, disk));
        if (_recent.Count > 4) _recent.Dequeue();
        var now = _clock.Elapsed.TotalSeconds;
        _points.Add((now, _recent.Average(r => r.Network), _recent.Average(r => r.Disk)));
        _points.RemoveAll(p => p.Time < now - Seconds - 2);
    }

    private void Frame(object? sender, EventArgs e)
    {
        if (IsVisible) InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width <= 0 || height <= 8) return;

        var grid = new Pen(Palette.Brush("#1FFFFFFF"), 1);
        for (var i = 0; i <= 3; i++)
        {
            var y = Math.Round(i * (height - 1) / 3) + 0.5;
            dc.DrawLine(grid, new Point(0, y), new Point(width, y));
        }
        if (_points.Count < 2) return;

        // The scale follows the highest value gently.
        var networkTarget = Math.Max(Floor, _points.Max(p => p.Network));
        var diskTarget = Math.Max(Floor, _points.Max(p => p.Disk));
        var ease = _running ? 0.08 : 1;
        _networkTop += (networkTarget - _networkTop) * ease;
        _diskTop += (diskTarget - _diskTop) * ease;

        var now = (_running ? _clock.Elapsed.TotalSeconds : _stoppedAt + Delay) - Delay;
        double X(double time) => width - (now - time) / Seconds * width;
        double Y(double share) => height - 2 - Math.Clamp(share, 0, 1) * (height - 6);

        var network = _points.Select(p => new Point(X(p.Time), Y(p.Network / _networkTop))).ToList();
        var disk = _points.Select(p => new Point(X(p.Time), Y(p.Disk / _diskTop))).ToList();

        dc.PushClip(new RectangleGeometry(new Rect(0, 0, width, height)));
        if (ShowNetwork)
        {
            dc.DrawGeometry(new LinearGradientBrush(Color.FromArgb(150, 59, 163, 255), Color.FromArgb(10, 59, 163, 255), 90),
                null, Curve(network, height));
            dc.DrawGeometry(null, new Pen(Palette.Brush("#3BA3FF"), 2), Curve(network, null));
        }
        dc.DrawGeometry(null, new Pen(Palette.Brush("#5CD66F"), 2), Curve(disk, null));
        dc.Pop();
    }

    // A smooth line through the points; with a floor, the area under it.
    private static Geometry Curve(List<Point> points, double? floor)
    {
        var geometry = new StreamGeometry();
        using (var pen = geometry.Open())
        {
            var closed = floor.HasValue;
            pen.BeginFigure(closed ? new Point(points[0].X, floor!.Value) : points[0], closed, closed);
            if (closed) pen.LineTo(points[0], false, false);
            for (var i = 0; i < points.Count - 1; i++)
            {
                Point a = points[Math.Max(0, i - 1)], b = points[i], c = points[i + 1],
                      d = points[Math.Min(points.Count - 1, i + 2)];
                // Kept between the two values, so the curve never dips below zero.
                double low = Math.Min(b.Y, c.Y), high = Math.Max(b.Y, c.Y);
                var first = new Point(b.X + (c.X - a.X) / 6, Math.Clamp(b.Y + (c.Y - a.Y) / 6, low, high));
                var second = new Point(c.X - (d.X - b.X) / 6, Math.Clamp(c.Y - (d.Y - b.Y) / 6, low, high));
                pen.BezierTo(first, second, c, true, true);
            }
            if (closed) pen.LineTo(new Point(points[^1].X, floor!.Value), false, false);
        }
        geometry.Freeze();
        return geometry;
    }
}
