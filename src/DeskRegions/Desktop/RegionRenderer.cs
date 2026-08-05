using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeskRegions.Models;
using DeskRegions.Services;
using WinForms = System.Windows.Forms;

namespace DeskRegions.Desktop;

public sealed class RegionRenderer
{
    private readonly AppSettingsService _settings;

    public RegionRenderer(AppSettingsService settings) => _settings = settings;

    public void Render(Canvas canvas, IEnumerable<Region> regions, WinForms.Screen screen, DpiScale dpi)
    {
        canvas.Children.Clear();
        foreach (var region in regions.Where(region => IsOnScreen(region, screen)))
        {
            var visual = CreateRegionVisual(region, dpi);
            Canvas.SetLeft(visual, (region.X - screen.Bounds.Left) / dpi.DpiScaleX);
            Canvas.SetTop(visual, (region.Y - screen.Bounds.Top) / dpi.DpiScaleY);
            canvas.Children.Add(visual);
        }
    }

    private FrameworkElement CreateRegionVisual(Region region, DpiScale dpi)
    {
        var scale = region.DisplayMode == RegionDisplayMode.FullyExpanded ? _settings.Settings.FullyExpandedScale : 1d;
        var physicalWidth = region.DisplayMode == RegionDisplayMode.Collapsed ? 88 : region.Width * scale;
        var physicalHeight = region.DisplayMode == RegionDisplayMode.Collapsed ? 44 : region.Height * scale;
        var border = new Border
        {
            Width = physicalWidth / dpi.DpiScaleX,
            Height = physicalHeight / dpi.DpiScaleY,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(region.Locked ? 1 : 2),
            BorderBrush = new SolidColorBrush(Colors.White) { Opacity = region.Locked ? .22 : .48 },
            Background = new SolidColorBrush(ParseColor(region.BackgroundColor)) { Opacity = region.BackgroundOpacity },
            IsHitTestVisible = false
        };
        border.Child = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(region.DisplayName) ? "区域" : region.DisplayName,
            Foreground = Brushes.White,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(12, 8, 12, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Top
        };
        return border;
    }

    private static bool IsOnScreen(Region region, WinForms.Screen screen) =>
        string.Equals(region.MonitorId, screen.DeviceName, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(region.MonitorId, "PRIMARY", StringComparison.OrdinalIgnoreCase) && screen.Primary;

    private static Color ParseColor(string value)
    {
        try { return (Color)ColorConverter.ConvertFromString(value)!; }
        catch { return Color.FromRgb(51, 65, 85); }
    }
}
