using System;
using DeskRegions.Interop;

namespace DeskRegions.Desktop;

public static class DesktopZOrderPolicy
{
    public static IntPtr SelectInsertAfter(IntPtr defView) =>
        defView != IntPtr.Zero
            ? defView
            : NativeMethods.HWND_BOTTOM;

    public static bool IsValid(int ourIndex, int defViewIndex, int? wallpaperIndex)
    {
        if (ourIndex < 0 || defViewIndex < 0 || ourIndex <= defViewIndex) return false;
        return wallpaperIndex is null || (wallpaperIndex.Value >= 0 && ourIndex < wallpaperIndex.Value);
    }
}

public sealed class DesktopZOrderException : InvalidOperationException
{
    public DesktopZOrderException(
        int ourIndex,
        int defViewIndex,
        int? wallpaperIndex,
        IntPtr ourHandle,
        IntPtr defViewHandle,
        IntPtr wallpaperHandle,
        string childWindowDump)
        : base(CreateMessage(
            ourIndex,
            defViewIndex,
            wallpaperIndex,
            ourHandle,
            defViewHandle,
            wallpaperHandle,
            childWindowDump))
    {
        OurIndex = ourIndex;
        DefViewIndex = defViewIndex;
        WallpaperIndex = wallpaperIndex;
        OurHandle = ourHandle;
        DefViewHandle = defViewHandle;
        WallpaperHandle = wallpaperHandle;
        ChildWindowDump = childWindowDump;
    }

    public int OurIndex { get; }
    public int DefViewIndex { get; }
    public int? WallpaperIndex { get; }
    public IntPtr OurHandle { get; }
    public IntPtr DefViewHandle { get; }
    public IntPtr WallpaperHandle { get; }
    public string ChildWindowDump { get; }

    public string Signature =>
        $"{OurIndex}|{DefViewIndex}|{WallpaperIndex?.ToString() ?? "none"}|" +
        $"0x{OurHandle.ToInt64():X}|0x{DefViewHandle.ToInt64():X}|0x{WallpaperHandle.ToInt64():X}";

    public string MeasurementText =>
        $"ourIndex={OurIndex}, defViewIndex={DefViewIndex}, wallpaperIndex={WallpaperIndex?.ToString() ?? "none"}";

    private static string CreateMessage(
        int ourIndex,
        int defViewIndex,
        int? wallpaperIndex,
        IntPtr ourHandle,
        IntPtr defViewHandle,
        IntPtr wallpaperHandle,
        string childWindowDump) =>
        $"DeskRegions region layer z-order check failed: " +
        $"ourIndex={ourIndex}, defViewIndex={defViewIndex}, wallpaperIndex={wallpaperIndex?.ToString() ?? "none"}; " +
        $"ourHandle=0x{ourHandle.ToInt64():X}, defViewHandle=0x{defViewHandle.ToInt64():X}, " +
        $"wallpaperHandle=0x{wallpaperHandle.ToInt64():X}." +
        Environment.NewLine + "Desktop host direct children (top to bottom):" +
        Environment.NewLine + childWindowDump;
}