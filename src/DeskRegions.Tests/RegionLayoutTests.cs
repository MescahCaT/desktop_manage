using System;
using System.Collections.Generic;
using System.Windows;
using DeskRegions.Models;
using DeskRegions.Services;
using Xunit;

namespace DeskRegions.Tests;

public sealed class RegionLayoutTests
{
    private static readonly DesktopGridMetrics Metrics = new(
        "TEST",
        new Rect(-1000, -1000, 2000, 2000),
        new GridPitch(75, 96),
        new Point(0, 0));

    [Fact]
    public void Snap_rounds_region_to_desktop_grid()
    {
        var service = new RegionLayoutService(new FixedGridProvider(Metrics));
        var region = new Region { MonitorId = "TEST", X = 19, Y = 31, Width = 101, Height = 93 };

        service.Snap(region);

        Assert.Equal(0, region.X);
        Assert.Equal(0, region.Y);
        Assert.Equal(150, region.Width);
        Assert.Equal(96, region.Height);
        Assert.Equal(2, region.GridColumns);
        Assert.Equal(1, region.GridRows);
    }

    [Fact]
    public void FindNearestAvailablePosition_uses_pitch_steps_and_avoids_overlap()
    {
        var service = new RegionLayoutService(new FixedGridProvider(Metrics));
        var existing = new Region { MonitorId = "TEST", X = 0, Y = 0, Width = 150, Height = 192 };
        var candidate = new Region { MonitorId = "TEST", X = 0, Y = 0, Width = 150, Height = 192 };

        service.FindNearestAvailablePosition(candidate, new[] { existing });

        Assert.False(service.Overlaps(candidate, existing));
        Assert.Equal(0, candidate.X % Metrics.Pitch.X);
        Assert.Equal(0, candidate.Y % Metrics.Pitch.Y);
    }

    [Fact]
    public void CalculateMinimumBounds_uses_desktop_pitch()
    {
        var service = new RegionLayoutService(new FixedGridProvider(Metrics));

        var bounds = service.CalculateMinimumBounds(itemCount: 5, columns: 2, monitorId: "TEST");

        Assert.Equal(150, bounds.Width);
        Assert.Equal(288, bounds.Height);
    }

    [Fact]
    public void Second_folder_converts_folder_only_region()
    {
        var region = new Region { RegionType = RegionType.Normal };
        var existing = new[] { new RegionItem { SourceType = ItemSourceType.Folder } };
        Assert.Equal(RegionType.Folder, RegionRules.ResolveTypeForAdd(region, existing, ItemSourceType.Folder));
    }

    [Fact]
    public void Second_folder_is_rejected_when_normal_region_has_files()
    {
        var region = new Region { RegionType = RegionType.Normal };
        var existing = new[] { new RegionItem { SourceType = ItemSourceType.Folder }, new RegionItem { SourceType = ItemSourceType.File } };
        Assert.Throws<InvalidOperationException>(() => RegionRules.ResolveTypeForAdd(region, existing, ItemSourceType.Folder));
    }

    [Fact]
    public void Folder_region_rejects_non_folder()
    {
        var region = new Region { RegionType = RegionType.Folder };
        Assert.Throws<InvalidOperationException>(() => RegionRules.ResolveTypeForAdd(region, Array.Empty<RegionItem>(), ItemSourceType.Shortcut));
    }

    private sealed class FixedGridProvider(DesktopGridMetrics metrics) : IDesktopGridProvider
    {
        public DesktopGridMetrics GetMetrics(string monitorId) => metrics;
    }
}
