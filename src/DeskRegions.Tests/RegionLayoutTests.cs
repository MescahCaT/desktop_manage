using Xunit;
using DeskRegions.Models;
using DeskRegions.Services;

namespace DeskRegions.Tests;

public sealed class RegionLayoutTests
{
    [Fact]
    public void Snap_rounds_region_to_grid()
    {
        var service = new RegionLayoutService();
        var region = new Region { X = 19, Y = 31, Width = 101, Height = 93 };
        service.Snap(region);
        Assert.Equal(16, region.X); Assert.Equal(32, region.Y); Assert.Equal(96, region.Width); Assert.Equal(96, region.Height);
    }

    [Fact]
    public void FindNearestAvailablePosition_avoids_overlap()
    {
        var service = new RegionLayoutService();
        var existing = new Region { X = 0, Y = 0, Width = 160, Height = 160 };
        var candidate = new Region { X = 0, Y = 0, Width = 160, Height = 160 };
        service.FindNearestAvailablePosition(candidate, new[] { existing });
        Assert.False(service.Overlaps(candidate, existing));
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
}

