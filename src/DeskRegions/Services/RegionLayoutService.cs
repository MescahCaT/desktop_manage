using DeskRegions.Models;

namespace DeskRegions.Services;

public sealed class RegionLayoutService
{
    public const double SnapSize = 16;

    public Region Snap(Region region)
    {
        region.X = Math.Round(region.X / SnapSize) * SnapSize;
        region.Y = Math.Round(region.Y / SnapSize) * SnapSize;
        region.Width = Math.Max(96, Math.Round(region.Width / SnapSize) * SnapSize);
        region.Height = Math.Max(64, Math.Round(region.Height / SnapSize) * SnapSize);
        return region;
    }

    public bool Overlaps(Region candidate, Region other) => candidate.MonitorId == other.MonitorId && candidate.X < other.X + other.Width && candidate.X + candidate.Width > other.X && candidate.Y < other.Y + other.Height && candidate.Y + candidate.Height > other.Y;

    public Region FindNearestAvailablePosition(Region candidate, IEnumerable<Region> existing)
    {
        Snap(candidate);
        var regions = existing.Where(r => r.Id != candidate.Id && r.MonitorId == candidate.MonitorId).ToArray();
        if (!regions.Any(r => Overlaps(candidate, r))) return candidate;
        for (var radius = 1; radius <= 128; radius++)
        {
            var offsets = new[] { (radius, 0), (-radius, 0), (0, radius), (0, -radius), (radius, radius), (-radius, radius), (radius, -radius), (-radius, -radius) };
            foreach (var (dx, dy) in offsets)
            {
                var x = candidate.X + dx * SnapSize; var y = candidate.Y + dy * SnapSize;
                var moved = CloneAt(candidate, x, y);
                if (!regions.Any(r => Overlaps(moved, r))) { candidate.X = x; candidate.Y = y; return candidate; }
            }
        }
        throw new InvalidOperationException("当前显示器没有足够空间放置区域。");
    }

    public (double Width, double Height) CalculateMinimumBounds(int itemCount, int columns)
    {
        columns = Math.Max(1, columns);
        var rows = Math.Max(1, (int)Math.Ceiling(itemCount / (double)columns));
        return (columns * 82 + 20, rows * 82 + 46);
    }

    private static Region CloneAt(Region source, double x, double y) => new() { Id = source.Id, MonitorId = source.MonitorId, X = x, Y = y, Width = source.Width, Height = source.Height };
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
