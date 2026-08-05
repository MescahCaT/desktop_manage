using System.Collections.Generic;
using System.Windows;
using DeskRegions.Services;
using Xunit;

namespace DeskRegions.Tests;

public sealed class DesktopGridServiceTests
{
    [Fact]
    public void DecodeExplorerPitch_reads_low_and_high_words()
    {
        var packed = new System.IntPtr((104 << 16) | 88);

        var pitch = DesktopGridService.DecodeExplorerPitch(packed);

        Assert.Equal(new GridPitch(88, 104), pitch);
    }

    [Fact]
    public void Metrics_are_cached_per_monitor_and_invalidation_reloads_only_target()
    {
        var reads = new Dictionary<string, int>();
        var service = new DesktopGridService(metricsReader: monitorId =>
        {
            reads[monitorId] = reads.GetValueOrDefault(monitorId) + 1;
            return Metrics(monitorId, new Rect(0, 0, 1000, 1000), new GridPitch(75, 96), new Point(0, 0));
        });

        _ = service.GetMetrics("A");
        _ = service.GetMetrics("A");
        _ = service.GetMetrics("B");
        service.Invalidate("A");
        _ = service.GetMetrics("A");
        _ = service.GetMetrics("B");

        Assert.Equal(2, reads["A"]);
        Assert.Equal(1, reads["B"]);
    }
    [Fact]
    public void ResolvePitch_prefers_explorer_value()
    {
        var log = new List<string>();

        var pitch = DesktopGridService.ResolvePitch(new GridPitch(88, 104), new GridPitch(75, 96), log.Add);

        Assert.Equal(new GridPitch(88, 104), pitch);
        Assert.Empty(log);
    }

    [Fact]
    public void ResolvePitch_falls_back_to_system_value_and_logs()
    {
        var log = new List<string>();

        var pitch = DesktopGridService.ResolvePitch(null, new GridPitch(80, 100), log.Add);

        Assert.Equal(new GridPitch(80, 100), pitch);
        Assert.Single(log);
        Assert.Contains("system icon spacing", log[0]);
    }

    [Fact]
    public void ResolvePitch_falls_back_to_hardcoded_value_and_logs()
    {
        var log = new List<string>();

        var pitch = DesktopGridService.ResolvePitch(null, new GridPitch(0, 0), log.Add);

        Assert.Equal(new GridPitch(75, 96), pitch);
        Assert.Single(log);
        Assert.Contains("hardcoded fallback", log[0]);
    }

    [Fact]
    public void SnapRect_handles_positive_coordinates()
    {
        var metrics = Metrics("RIGHT", new Rect(0, 0, 1000, 1000), new GridPitch(100, 100), new Point(0, 0));

        var snapped = DesktopGridGeometry.SnapRect(new Rect(43, 61, 171, 166), metrics);

        Assert.Equal(new Rect(0, 100, 200, 100), snapped);
    }

    [Fact]
    public void SnapRect_handles_negative_coordinates()
    {
        var metrics = Metrics("LEFT", new Rect(-1000, -1000, 1000, 1000), new GridPitch(100, 100), new Point(0, 0));

        var snapped = DesktopGridGeometry.SnapRect(new Rect(-264, -244, 173, 178), metrics);

        Assert.Equal(new Rect(-300, -200, 200, 100), snapped);
    }

    [Fact]
    public void SnapRect_enforces_at_least_one_cell()
    {
        var metrics = Metrics("RIGHT", new Rect(0, 0, 1000, 1000), new GridPitch(100, 100), new Point(0, 0));

        var snapped = DesktopGridGeometry.SnapRect(new Rect(20, 20, 5, 5), metrics);

        Assert.Equal(new Rect(0, 0, 100, 100), snapped);
    }

    [Fact]
    public void SnapRect_selects_monitor_containing_rectangle_center()
    {
        var monitors = new[]
        {
            Metrics("LEFT", new Rect(-1000, 0, 1000, 1000), new GridPitch(100, 100), new Point(-1000, 0)),
            Metrics("RIGHT", new Rect(0, 0, 1000, 1000), new GridPitch(50, 50), new Point(0, 0))
        };

        var snapped = DesktopGridGeometry.SnapRect(new Rect(-100, 110, 300, 160), monitors);

        Assert.Equal(new Rect(0, 100, 200, 150), snapped);
    }

    [Fact]
    public void CellsOf_and_RectOf_round_trip_spans()
    {
        var metrics = Metrics("TEST", new Rect(-1000, -1000, 3000, 3000), new GridPitch(75, 96), new Point(10, 20));
        var rect = DesktopGridGeometry.RectOf(-2, 3, 4, 5, metrics);

        var cells = DesktopGridGeometry.CellsOf(rect, metrics);

        Assert.Equal((-140d, 308d, 300d, 480d), (rect.X, rect.Y, rect.Width, rect.Height));
        Assert.Equal((4, 5), cells);
    }

    private static DesktopGridMetrics Metrics(string id, Rect bounds, GridPitch pitch, Point origin) => new(id, bounds, pitch, origin);
}


