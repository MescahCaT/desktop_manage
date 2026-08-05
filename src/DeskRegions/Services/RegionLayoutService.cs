using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using DeskRegions.Models;

namespace DeskRegions.Services;

public sealed class RegionLayoutService
{
    private readonly IDesktopGridProvider _grid;

    public RegionLayoutService(IDesktopGridProvider grid) => _grid = grid;

    public Region Snap(Region region)
    {
        var metrics = _grid.GetMetrics(region.MonitorId);
        var snapped = DesktopGridGeometry.SnapRect(new Rect(region.X, region.Y, region.Width, region.Height), metrics);
        region.X = snapped.X;
        region.Y = snapped.Y;
        region.Width = snapped.Width;
        region.Height = snapped.Height;
        region.GridPitchX = metrics.Pitch.X;
        region.GridPitchY = metrics.Pitch.Y;
        return region;
    }

    public bool Overlaps(Region candidate, Region other) =>
        candidate.MonitorId == other.MonitorId &&
        candidate.X < other.X + other.Width && candidate.X + candidate.Width > other.X &&
        candidate.Y < other.Y + other.Height && candidate.Y + candidate.Height > other.Y;

    public Region FindNearestAvailablePosition(Region candidate, IEnumerable<Region> existing)
    {
        Snap(candidate);
        var metrics = _grid.GetMetrics(candidate.MonitorId);
        var regions = existing.Where(r => r.Id != candidate.Id && r.MonitorId == candidate.MonitorId).ToArray();
        if (!regions.Any(r => Overlaps(candidate, r))) return candidate;

        var original = new Rect(candidate.X, candidate.Y, candidate.Width, candidate.Height);
        for (var radius = 1; radius <= 128; radius++)
        {
            var offsets = new[]
            {
                (radius, 0), (-radius, 0), (0, radius), (0, -radius),
                (radius, radius), (-radius, radius), (radius, -radius), (-radius, -radius)
            };
            foreach (var (dx, dy) in offsets)
            {
                var raw = new Rect(
                    original.X + dx * metrics.Pitch.X,
                    original.Y + dy * metrics.Pitch.Y,
                    original.Width,
                    original.Height);
                var snapped = DesktopGridGeometry.SnapRect(raw, metrics);
                var moved = CloneAt(candidate, snapped.X, snapped.Y, snapped.Width, snapped.Height);
                if (regions.Any(r => Overlaps(moved, r))) continue;
                CopyGeometry(moved, candidate);
                return candidate;
            }
        }
        throw new InvalidOperationException("当前显示器没有足够空间放置区域。");
    }

    public (double Width, double Height) CalculateMinimumBounds(int itemCount, int columns, string monitorId)
    {
        var pitch = _grid.GetMetrics(monitorId).Pitch;
        columns = Math.Max(1, columns);
        var rows = Math.Max(1, (int)Math.Ceiling(itemCount / (double)columns));
        return (columns * pitch.X, rows * pitch.Y);
    }

    private static Region CloneAt(Region source, double x, double y, double width, double height) => new()
    {
        Id = source.Id,
        MonitorId = source.MonitorId,
        X = x,
        Y = y,
        Width = width,
        Height = height,
        GridPitchX = source.GridPitchX,
        GridPitchY = source.GridPitchY
    };

    private static void CopyGeometry(Region source, Region target)
    {
        target.X = source.X;
        target.Y = source.Y;
        target.Width = source.Width;
        target.Height = source.Height;
        target.GridPitchX = source.GridPitchX;
        target.GridPitchY = source.GridPitchY;
    }
}

public static class RegionRules
{
    public static RegionType ResolveTypeForAdd(Region region, IReadOnlyCollection<RegionItem> existing, ItemSourceType incoming)
    {
        if (region.RegionType == RegionType.Folder && incoming != ItemSourceType.Folder) throw new InvalidOperationException("文件夹区域只能放置文件夹。");
        if (region.RegionType == RegionType.Normal && incoming == ItemSourceType.Folder && existing.Any(i => i.SourceType == ItemSourceType.Folder))
        {
            if (existing.All(i => i.SourceType == ItemSourceType.Folder)) return RegionType.Folder;
            throw new InvalidOperationException("普通区域最多只能放置一个文件夹。");
        }
        return region.RegionType;
    }
}

