using System;
using System.IO;

namespace DeskRegions.Models;

public enum RegionDisplayMode { Collapsed, Expanded, FullyExpanded }
public enum RegionLayerMode { Bottom, Top }
public enum RegionType { Normal, Folder }
public enum ItemSourceType { File, Folder, Shortcut, ThisPc, RecycleBin, UserFolder, Network }
public enum FileManagementMode { Reference, Move }
public enum RegionDeleteMode { DeleteRegionOnly, ReturnToDesktop, RecycleRealContent }

public sealed class Region
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string? DisplayName { get; set; }
    public RegionDisplayMode DisplayMode { get; set; } = RegionDisplayMode.Expanded;
    public RegionLayerMode LayerMode { get; set; } = RegionLayerMode.Bottom;
    public bool Locked { get; set; }
    public RegionType RegionType { get; set; } = RegionType.Normal;
    public string BackgroundColor { get; set; } = "#334155";
    public double BackgroundOpacity { get; set; } = 0.78;
    public int GridColumns { get; set; } = 4;
    public int GridRows { get; set; } = 3;
    public string MonitorId { get; set; } = "PRIMARY";
    public double X { get; set; } = 32;
    public double Y { get; set; } = 32;
    public double Width { get; set; } = 360;
    public double Height { get; set; } = 230;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public Region Clone() => (Region)MemberwiseClone();
}

public sealed class RegionItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RegionId { get; set; }
    public ItemSourceType SourceType { get; set; }
    public string SourcePath { get; set; } = string.Empty;
    public string? ShellIdentifier { get; set; }
    public string? DisplayNameOverride { get; set; }
    public int GridX { get; set; }
    public int GridY { get; set; }
    public int SortOrder { get; set; }
    public bool IsBroken { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class AppSettings
{
    public FileManagementMode FileManagementMode { get; set; } = FileManagementMode.Reference;
    public bool StartWithWindows { get; set; }
    public bool ShowSystemIcons { get; set; } = true;
    public bool DesktopCaptureEnabled { get; set; } = false;
    public bool DesktopCaptureAcknowledged { get; set; }
    public bool ShowBrokenReferenceWarnings { get; set; } = true;
    public bool FolderRegionConversionNoticeShown { get; set; }
    public int LongPressMilliseconds { get; set; } = 600;
    public int DefaultGridColumns { get; set; } = 4;
    public int DefaultGridRows { get; set; } = 3;
    public double FullyExpandedScale { get; set; } = 1.5;
    public string ThemeColor { get; set; } = "#334155";
    public string CreateRegionHotkey { get; set; } = "Ctrl+Alt+R";
    public string ToggleRegionHotkey { get; set; } = "Ctrl+Alt+Space";
    public string ToggleLayerHotkey { get; set; } = "Ctrl+Alt+T";
}

public sealed class DesktopItem
{
    public string DisplayName { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
    public string? ShellIdentifier { get; init; }
    public ItemSourceType SourceType { get; init; }
    public bool Exists => SourceType is ItemSourceType.ThisPc or ItemSourceType.RecycleBin or ItemSourceType.UserFolder or ItemSourceType.Network || File.Exists(Path) || Directory.Exists(Path);
}



