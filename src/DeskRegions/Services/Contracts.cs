using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DeskRegions.Models;

namespace DeskRegions.Services;

public interface IRegionService
{
    IReadOnlyList<Region> Regions { get; }
    IReadOnlyList<RegionItem> Items { get; }
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task<Region> CreateRegionAsync(Region? template = null, CancellationToken cancellationToken = default);
    Task UpdateRegionAsync(Region region, CancellationToken cancellationToken = default);
    Task DeleteRegionAsync(Guid regionId, CancellationToken cancellationToken = default);
    Task AddItemAsync(RegionItem item, CancellationToken cancellationToken = default);
    Task MoveItemAsync(Guid itemId, Guid targetRegionId, CancellationToken cancellationToken = default);
    Task UpdateItemAsync(RegionItem item, CancellationToken cancellationToken = default);
    Task RemoveItemAsync(Guid itemId, CancellationToken cancellationToken = default);
    Region? FindRegion(Guid regionId);
    IReadOnlyList<RegionItem> GetItems(Guid regionId);
}

public interface IDesktopHost
{
    Task AttachAsync(CancellationToken cancellationToken = default);
    Task DetachAsync(CancellationToken cancellationToken = default);
    void SetLayerMode(RegionLayerMode mode);
    void RefreshShellItems();
    bool IsAttached { get; }
}

public interface IFileOperationService
{
    Task MoveFileAsync(string sourcePath, string destinationFolder, CancellationToken cancellationToken = default);
    Task MoveToRecycleBinAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default);
    bool IsSafeShortcut(string path);
}

public interface IRecoveryAgent
{
    Task RegisterDesktopOwnershipAsync(CancellationToken cancellationToken = default);
    Task RestoreNativeDesktopAsync(CancellationToken cancellationToken = default);
    Task RestoreAfterExplorerRestartAsync(CancellationToken cancellationToken = default);
    bool DetectMainProcessFailure();
    Task StartAsync(CancellationToken cancellationToken = default);
}





