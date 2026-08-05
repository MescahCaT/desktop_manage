using System;
using System.Windows;
using DeskRegions.Desktop;
using DeskRegions.Services;
using Xunit;

namespace DeskRegions.Tests;

public sealed class DesktopPolicyTests
{
    [Fact]
    public void SelectInsertAfter_uses_defview_when_present()
    {
        var defView = new IntPtr(0x1234);

        var insertAfter = DesktopZOrderPolicy.SelectInsertAfter(defView);

        Assert.Equal(defView, insertAfter);
    }

    [Fact]
    public void SelectInsertAfter_uses_hwnd_bottom_when_defview_is_missing()
    {
        var insertAfter = DesktopZOrderPolicy.SelectInsertAfter(IntPtr.Zero);

        Assert.Equal(new IntPtr(1), insertAfter);
    }

    [Fact]
    public void ZOrder_is_valid_between_defview_and_wallpaper()
    {
        Assert.True(DesktopZOrderPolicy.IsValid(ourIndex: 1, defViewIndex: 0, wallpaperIndex: 2));
    }

    [Fact]
    public void ZOrder_is_invalid_when_layer_is_below_wallpaper()
    {
        Assert.False(DesktopZOrderPolicy.IsValid(ourIndex: 3, defViewIndex: 0, wallpaperIndex: 2));
    }

    [Fact]
    public void ZOrder_is_invalid_when_layer_is_above_defview_with_wallpaper()
    {
        Assert.False(DesktopZOrderPolicy.IsValid(ourIndex: 0, defViewIndex: 1, wallpaperIndex: 2));
    }

    [Fact]
    public void ZOrder_is_valid_below_defview_without_wallpaper()
    {
        Assert.True(DesktopZOrderPolicy.IsValid(ourIndex: 1, defViewIndex: 0, wallpaperIndex: null));
    }

    [Fact]
    public void ZOrder_is_invalid_above_defview_without_wallpaper()
    {
        Assert.False(DesktopZOrderPolicy.IsValid(ourIndex: 0, defViewIndex: 1, wallpaperIndex: null));
    }

    [Fact]
    public void ZOrder_is_invalid_when_defview_is_missing()
    {
        Assert.False(DesktopZOrderPolicy.IsValid(ourIndex: 0, defViewIndex: -1, wallpaperIndex: null));
    }

    [Fact]
    public void Creation_threshold_accepts_exactly_two_grid_pitches()
    {
        Assert.True(RegionCreationPolicy.MeetsMinimumSize(
            new Rect(0, 0, 150, 192),
            new GridPitch(75, 96)));
    }

    [Fact]
    public void Creation_threshold_rejects_width_below_two_grid_pitches()
    {
        Assert.False(RegionCreationPolicy.MeetsMinimumSize(
            new Rect(0, 0, 149, 192),
            new GridPitch(75, 96)));
    }

    [Fact]
    public void Creation_threshold_rejects_height_below_two_grid_pitches()
    {
        Assert.False(RegionCreationPolicy.MeetsMinimumSize(
            new Rect(0, 0, 150, 191),
            new GridPitch(75, 96)));
    }
    [Fact]
    public void Monitor_snapshot_same_value_skips_rebuild()
    {
        const string snapshot = @"\\.\DISPLAY1|0|0|1920|1080";

        Assert.False(MonitorSnapshot.ShouldRebuild(snapshot, snapshot));
    }

    [Fact]
    public void Monitor_snapshot_resolution_change_requires_rebuild()
    {
        var previous = MonitorSnapshot.Capture(new[]
        {
            (@"\\.\DISPLAY1", 0, 0, 1920, 1080)
        });
        var current = MonitorSnapshot.Capture(new[]
        {
            (@"\\.\DISPLAY1", 0, 0, 2560, 1440)
        });

        Assert.True(MonitorSnapshot.ShouldRebuild(previous, current));
    }

    [Fact]
    public void Monitor_snapshot_monitor_count_change_requires_rebuild()
    {
        var previous = MonitorSnapshot.Capture(new[]
        {
            (@"\\.\DISPLAY1", 0, 0, 1920, 1080)
        });
        var current = MonitorSnapshot.Capture(new[]
        {
            (@"\\.\DISPLAY1", 0, 0, 1920, 1080),
            (@"\\.\DISPLAY2", 1920, 0, 1920, 1080)
        });

        Assert.True(MonitorSnapshot.ShouldRebuild(previous, current));
    }

    [Fact]
    public void Monitor_snapshot_device_name_change_requires_rebuild()
    {
        var previous = MonitorSnapshot.Capture(new[]
        {
            (@"\\.\DISPLAY1", 0, 0, 1920, 1080)
        });
        var current = MonitorSnapshot.Capture(new[]
        {
            (@"\\.\DISPLAY9", 0, 0, 1920, 1080)
        });

        Assert.True(MonitorSnapshot.ShouldRebuild(previous, current));
    }

    [Fact]
    public void Monitor_snapshot_capture_is_independent_of_enumeration_order()
    {
        var first = MonitorSnapshot.Capture(new[]
        {
            (@"\\.\DISPLAY2", 1920, 0, 1920, 1080),
            (@"\\.\DISPLAY1", 0, 0, 1920, 1080)
        });
        var second = MonitorSnapshot.Capture(new[]
        {
            (@"\\.\DISPLAY1", 0, 0, 1920, 1080),
            (@"\\.\DISPLAY2", 1920, 0, 1920, 1080)
        });

        Assert.Equal(first, second);
    }
}