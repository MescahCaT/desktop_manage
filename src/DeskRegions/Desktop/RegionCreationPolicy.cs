using System.Windows;
using DeskRegions.Services;

namespace DeskRegions.Desktop;

public static class RegionCreationPolicy
{
    public static bool MeetsMinimumSize(Rect previewRect, GridPitch pitch) =>
        pitch.IsValid &&
        previewRect.Width >= 2 * pitch.X &&
        previewRect.Height >= 2 * pitch.Y;
}