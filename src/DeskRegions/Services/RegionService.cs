using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DeskRegions.Models;

namespace DeskRegions.Services;

public sealed class RegionService : IRegionService
{
    private readonly DatabaseService _database;
    private readonly DesktopGridService _grid;
    private readonly List<Region> _regions = [];
    private readonly List<RegionItem> _items = [];
    private readonly object _gate = new();
    private readonly RegionLayoutService _layout;

    public RegionService(DatabaseService database, DesktopGridService grid)
    {
        _database = database;
        _grid = grid;
        _layout = new RegionLayoutService(grid);
    }

    public RegionService(DatabaseService database) : this(database, new DesktopGridService()) { }

    public IReadOnlyList<Region> Regions { get { lock (_gate) return _regions.Select(r => r.Clone()).ToArray(); } }
    public IReadOnlyList<RegionItem> Items { get { lock (_gate) return _items.ToArray(); } }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _database.InitializeAsync(cancellationToken);
        var regions = await _database.LoadRegionsAsync(cancellationToken);
        foreach (var region in regions) ApplyPitch(region);
        var items = await _database.LoadItemsAsync(cancellationToken);
        lock (_gate)
        {
            _regions.Clear();
            _regions.AddRange(regions);
            _items.Clear();
            _items.AddRange(items);
        }
        ReconcileBrokenItems();
    }

    public async Task<Region> CreateRegionAsync(Region? template = null, CancellationToken cancellationToken = default)
    {
        Region candidate;
        lock (_gate)
        {
            candidate = (template ?? new Region()).Clone();
            candidate.Id = candidate.Id == Guid.Empty ? Guid.NewGuid() : candidate.Id;
            candidate.CreatedAtUtc = candidate.CreatedAtUtc == default ? DateTime.UtcNow : candidate.CreatedAtUtc;
            candidate.UpdatedAtUtc = DateTime.UtcNow;
            _layout.FindNearestAvailablePosition(candidate, _regions);
        }
        await _database.SaveRegionAsync(candidate, cancellationToken);
        lock (_gate) _regions.Add(candidate);
        return candidate.Clone();
    }

    public async Task UpdateRegionAsync(Region region, CancellationToken cancellationToken = default)
    {
        var candidate = region.Clone();
        candidate.BackgroundOpacity = Math.Clamp(candidate.BackgroundOpacity, 0.05, 1.0);
        candidate.UpdatedAtUtc = DateTime.UtcNow;
        lock (_gate)
        {
            if (_regions.All(r => r.Id != candidate.Id)) throw new InvalidOperationException("区域不存在。");
            _layout.FindNearestAvailablePosition(candidate, _regions);
        }
        await _database.SaveRegionAsync(candidate, cancellationToken);
        lock (_gate)
        {
            var index = _regions.FindIndex(r => r.Id == candidate.Id);
            if (index >= 0) _regions[index] = candidate;
        }
        Copy(candidate, region);
    }

    public async Task DeleteRegionAsync(Guid regionId, CancellationToken cancellationToken = default)
    {
        await _database.DeleteRegionAsync(regionId, cancellationToken);
        lock (_gate)
        {
            _regions.RemoveAll(r => r.Id == regionId);
            _items.RemoveAll(i => i.RegionId == regionId);
        }
    }

    public async Task AddItemAsync(RegionItem item, CancellationToken cancellationToken = default)
    {
        Region owner;
        RegionType newType;
        lock (_gate)
        {
            owner = _regions.FirstOrDefault(r => r.Id == item.RegionId) ?? throw new InvalidOperationException("区域不存在。");
            if (_items.Any(i => i.RegionId == item.RegionId && string.Equals(i.SourcePath, item.SourcePath, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("该项目已在区域中。");
            var regionItems = _items.Where(i => i.RegionId == owner.Id).ToList();
            newType = RegionRules.ResolveTypeForAdd(owner, regionItems, item.SourceType);
            var position = FindNextCell(owner, regionItems);
            item.GridX = position.x;
            item.GridY = position.y;
            item.SortOrder = regionItems.Count;
            item.UpdatedAtUtc = DateTime.UtcNow;
        }
        await _database.SaveItemAsync(item, cancellationToken);
        if (newType != owner.RegionType)
        {
            var changed = owner.Clone();
            changed.RegionType = newType;
            try { await _database.SaveRegionAsync(changed, cancellationToken); }
            catch { await _database.DeleteItemAsync(item.Id, CancellationToken.None); throw; }
            lock (_gate)
            {
                var index = _regions.FindIndex(r => r.Id == owner.Id);
                if (index >= 0) _regions[index] = changed;
            }
        }
        lock (_gate) _items.Add(item);
    }

    public async Task MoveItemAsync(Guid itemId, Guid targetRegionId, CancellationToken cancellationToken = default)
    {
        RegionItem item;
        Region target;
        RegionType newType;
        int x, y;
        lock (_gate)
        {
            item = _items.FirstOrDefault(i => i.Id == itemId) ?? throw new InvalidOperationException("图标入口不存在。");
            if (item.RegionId == targetRegionId) return;
            target = _regions.FirstOrDefault(r => r.Id == targetRegionId) ?? throw new InvalidOperationException("目标区域不存在。");
            if (_items.Any(i => i.RegionId == targetRegionId && i.Id != item.Id && string.Equals(i.SourcePath, item.SourcePath, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("目标区域已有同一入口。");
            var targetItems = _items.Where(i => i.RegionId == targetRegionId && i.Id != item.Id).ToList();
            newType = RegionRules.ResolveTypeForAdd(target, targetItems, item.SourceType);
            (x, y) = FindNextCell(target, targetItems);
        }
        var oldRegionId = item.RegionId;
        var oldX = item.GridX;
        var oldY = item.GridY;
        item.RegionId = targetRegionId;
        item.GridX = x;
        item.GridY = y;
        item.UpdatedAtUtc = DateTime.UtcNow;
        try
        {
            await _database.SaveItemAsync(item, cancellationToken);
            if (newType != target.RegionType)
            {
                var changed = target.Clone();
                changed.RegionType = newType;
                await _database.SaveRegionAsync(changed, cancellationToken);
                lock (_gate)
                {
                    var index = _regions.FindIndex(r => r.Id == changed.Id);
                    if (index >= 0) _regions[index] = changed;
                }
            }
        }
        catch
        {
            item.RegionId = oldRegionId;
            item.GridX = oldX;
            item.GridY = oldY;
            throw;
        }
    }

    public async Task UpdateItemAsync(RegionItem item, CancellationToken cancellationToken = default)
    {
        item.IsBroken = IsBroken(item);
        item.UpdatedAtUtc = DateTime.UtcNow;
        await _database.SaveItemAsync(item, cancellationToken);
        lock (_gate)
        {
            var index = _items.FindIndex(i => i.Id == item.Id);
            if (index < 0) throw new InvalidOperationException("图标入口不存在。");
            _items[index] = item;
        }
    }

    public async Task RemoveItemAsync(Guid itemId, CancellationToken cancellationToken = default)
    {
        await _database.DeleteItemAsync(itemId, cancellationToken);
        lock (_gate) _items.RemoveAll(i => i.Id == itemId);
    }

    public Region? FindRegion(Guid regionId) { lock (_gate) return _regions.FirstOrDefault(r => r.Id == regionId)?.Clone(); }
    public IReadOnlyList<RegionItem> GetItems(Guid regionId) { lock (_gate) return _items.Where(i => i.RegionId == regionId).OrderBy(i => i.SortOrder).ToArray(); }
    public void RefreshBrokenItemState() => ReconcileBrokenItems();

    private void ApplyPitch(Region region)
    {
        var pitch = _grid.GetMetrics(region.MonitorId).Pitch;
        region.GridPitchX = pitch.X;
        region.GridPitchY = pitch.Y;
    }

    private static (int x, int y) FindNextCell(Region region, IReadOnlyList<RegionItem> items)
    {
        var columns = region.GridColumns;
        var rows = region.GridRows;
        var used = items.Select(i => (i.GridX, i.GridY)).ToHashSet();
        for (var y = 0; y < rows; y++)
            for (var x = 0; x < columns; x++)
                if (!used.Contains((x, y))) return (x, y);
        var next = items.Count;
        return (next % columns, next / columns);
    }

    private void ReconcileBrokenItems()
    {
        lock (_gate)
            foreach (var item in _items) item.IsBroken = IsBroken(item);
    }

    private static bool IsBroken(RegionItem item) =>
        item.SourceType is not (ItemSourceType.ThisPc or ItemSourceType.RecycleBin or ItemSourceType.UserFolder or ItemSourceType.Network) &&
        !File.Exists(item.SourcePath) && !Directory.Exists(item.SourcePath);

    private static void Copy(Region source, Region target)
    {
        target.DisplayName = source.DisplayName;
        target.DisplayMode = source.DisplayMode;
        target.LayerMode = source.LayerMode;
        target.Locked = source.Locked;
        target.RegionType = source.RegionType;
        target.BackgroundColor = source.BackgroundColor;
        target.BackgroundOpacity = source.BackgroundOpacity;
        target.MonitorId = source.MonitorId;
        target.X = source.X;
        target.Y = source.Y;
        target.Width = source.Width;
        target.Height = source.Height;
        target.GridPitchX = source.GridPitchX;
        target.GridPitchY = source.GridPitchY;
        target.CreatedAtUtc = source.CreatedAtUtc;
        target.UpdatedAtUtc = source.UpdatedAtUtc;
    }
}
