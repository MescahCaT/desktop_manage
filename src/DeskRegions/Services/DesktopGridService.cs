using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using DeskRegions.Interop;
using WinForms = System.Windows.Forms;

namespace DeskRegions.Services;

public readonly record struct GridPitch(double X, double Y)
{
    public bool IsValid => X > 0 && Y > 0;
}

public readonly record struct DesktopGridMetrics(string MonitorId, Rect Bounds, GridPitch Pitch, Point Origin);

public static class DesktopGridGeometry
{
    public static Rect SnapRect(Rect raw, DesktopGridMetrics metrics)
    {
        if (!metrics.Pitch.IsValid) throw new ArgumentOutOfRangeException(nameof(metrics), "Grid pitch must be positive.");
        var bounds = metrics.Bounds;
        var minCol = (int)Math.Ceiling((bounds.Left - metrics.Origin.X) / metrics.Pitch.X);
        var maxCol = (int)Math.Floor((bounds.Right - metrics.Origin.X) / metrics.Pitch.X);
        var minRow = (int)Math.Ceiling((bounds.Top - metrics.Origin.Y) / metrics.Pitch.Y);
        var maxRow = (int)Math.Floor((bounds.Bottom - metrics.Origin.Y) / metrics.Pitch.Y);
        if (maxCol <= minCol || maxRow <= minRow) return bounds;

        var leftCol = Math.Clamp(RoundCell(raw.Left, metrics.Origin.X, metrics.Pitch.X), minCol, maxCol - 1);
        var rightCol = Math.Clamp(RoundCell(raw.Right, metrics.Origin.X, metrics.Pitch.X), leftCol + 1, maxCol);
        var topRow = Math.Clamp(RoundCell(raw.Top, metrics.Origin.Y, metrics.Pitch.Y), minRow, maxRow - 1);
        var bottomRow = Math.Clamp(RoundCell(raw.Bottom, metrics.Origin.Y, metrics.Pitch.Y), topRow + 1, maxRow);

        return new Rect(
            metrics.Origin.X + leftCol * metrics.Pitch.X,
            metrics.Origin.Y + topRow * metrics.Pitch.Y,
            (rightCol - leftCol) * metrics.Pitch.X,
            (bottomRow - topRow) * metrics.Pitch.Y);
    }

    public static Rect SnapRect(Rect raw, IReadOnlyList<DesktopGridMetrics> monitors)
    {
        if (monitors.Count == 0) throw new ArgumentException("At least one monitor is required.", nameof(monitors));
        var selected = monitors
            .Select(m => (Metrics: m, Area: IntersectionArea(raw, m.Bounds), ContainsCenter: m.Bounds.Contains(Center(raw))))
            .OrderByDescending(x => x.ContainsCenter)
            .ThenByDescending(x => x.Area)
            .First().Metrics;
        return SnapRect(raw, selected);
    }

    public static (int Cols, int Rows) CellsOf(Rect rect, DesktopGridMetrics metrics) =>
        (Math.Max(1, (int)Math.Round(rect.Width / metrics.Pitch.X)),
         Math.Max(1, (int)Math.Round(rect.Height / metrics.Pitch.Y)));

    public static Rect RectOf(int col, int row, int colSpan, int rowSpan, DesktopGridMetrics metrics)
    {
        if (colSpan < 1) throw new ArgumentOutOfRangeException(nameof(colSpan));
        if (rowSpan < 1) throw new ArgumentOutOfRangeException(nameof(rowSpan));
        return new Rect(
            metrics.Origin.X + col * metrics.Pitch.X,
            metrics.Origin.Y + row * metrics.Pitch.Y,
            colSpan * metrics.Pitch.X,
            rowSpan * metrics.Pitch.Y);
    }

    private static int RoundCell(double coordinate, double origin, double pitch) =>
        (int)Math.Round((coordinate - origin) / pitch, MidpointRounding.AwayFromZero);

    private static Point Center(Rect rect) => new(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);

    private static double IntersectionArea(Rect left, Rect right)
    {
        var intersection = Rect.Intersect(left, right);
        return intersection.IsEmpty ? 0 : intersection.Width * intersection.Height;
    }
}

public interface IDesktopGridProvider
{
    DesktopGridMetrics GetMetrics(string monitorId);
}

public sealed class DesktopGridService : IDesktopGridProvider
{
    public static readonly GridPitch HardcodedFallbackPitch = new(75, 96);
    private readonly object _gate = new();
    private readonly Dictionary<string, DesktopGridMetrics> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<string> _log;
    private readonly Func<string, DesktopGridMetrics> _metricsReader;

    public DesktopGridService(Action<string>? log = null, Func<string, DesktopGridMetrics>? metricsReader = null)
    {
        _log = log ?? WriteLog;
        _metricsReader = metricsReader ?? ReadMetrics;
    }

    public DesktopGridMetrics GetMetrics(string monitorId)
    {
        lock (_gate)
        {
            if (_cache.TryGetValue(monitorId, out var cached)) return cached;
            var metrics = _metricsReader(monitorId);
            _cache[monitorId] = metrics;
            return metrics;
        }
    }

    public IReadOnlyList<DesktopGridMetrics> GetAllMetrics() =>
        WinForms.Screen.AllScreens.Select(screen => GetMetrics(screen.DeviceName)).ToArray();

    public Rect SnapRect(string monitorId, Rect raw) => DesktopGridGeometry.SnapRect(raw, GetMetrics(monitorId));
    public Rect SnapRect(Rect raw) => DesktopGridGeometry.SnapRect(raw, GetAllMetrics());
    public (int Cols, int Rows) CellsOf(string monitorId, Rect rect) => DesktopGridGeometry.CellsOf(rect, GetMetrics(monitorId));
    public Rect RectOf(string monitorId, int col, int row, int colSpan, int rowSpan) => DesktopGridGeometry.RectOf(col, row, colSpan, rowSpan, GetMetrics(monitorId));

    public void Invalidate(string? monitorId = null)
    {
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(monitorId)) _cache.Clear();
            else _cache.Remove(monitorId);
        }
    }

    public static GridPitch? DecodeExplorerPitch(IntPtr packed)
    {
        var value = unchecked((uint)packed.ToInt64());
        var x = value & 0xFFFF;
        var y = (value >> 16) & 0xFFFF;
        return x > 0 && y > 0 ? new GridPitch(x, y) : null;
    }

    public static GridPitch ResolvePitch(GridPitch? explorerPitch, GridPitch? systemPitch, Action<string>? log = null)
    {
        if (explorerPitch is { IsValid: true } explorer) return explorer;
        if (systemPitch is { IsValid: true } system)
        {
            log?.Invoke($"LVM_GETITEMSPACING unavailable; using system icon spacing {system.X}x{system.Y}.");
            return system;
        }
        log?.Invoke($"Desktop icon spacing unavailable; using hardcoded fallback {HardcodedFallbackPitch.X}x{HardcodedFallbackPitch.Y}.");
        return HardcodedFallbackPitch;
    }

    private DesktopGridMetrics ReadMetrics(string monitorId)
    {
        var screen = ResolveScreen(monitorId);
        var bounds = new Rect(screen.Bounds.Left, screen.Bounds.Top, screen.Bounds.Width, screen.Bounds.Height);
        var listView = NativeMethods.FindDesktopListView();
        GridPitch? explorerPitch = null;
        Point origin = bounds.TopLeft;

        if (listView != IntPtr.Zero)
        {
            explorerPitch = DecodeExplorerPitch(NativeMethods.SendMessage(
                listView,
                NativeMethods.LVM_GETITEMSPACING,
                IntPtr.Zero,
                IntPtr.Zero));

            var point = new NativeMethods.POINT(0, 0);
            if (NativeMethods.ClientToScreen(listView, ref point)) origin = new Point(point.X, point.Y);
            else _log("ClientToScreen(SysListView32) failed; using monitor bounds as grid origin.");
        }
        else
        {
            _log("SysListView32 unavailable; using fallback pitch and monitor bounds as grid origin.");
        }

        var systemPitch = new GridPitch(
            SystemParameters.IconHorizontalSpacing,
            SystemParameters.IconVerticalSpacing);
        return new DesktopGridMetrics(screen.DeviceName, bounds, ResolvePitch(explorerPitch, systemPitch, _log), origin);
    }

    private static WinForms.Screen ResolveScreen(string monitorId)
    {
        if (string.Equals(monitorId, "PRIMARY", StringComparison.OrdinalIgnoreCase))
            return WinForms.Screen.PrimaryScreen ?? WinForms.Screen.AllScreens[0];
        return WinForms.Screen.AllScreens.FirstOrDefault(screen => string.Equals(screen.DeviceName, monitorId, StringComparison.OrdinalIgnoreCase))
            ?? WinForms.Screen.PrimaryScreen
            ?? WinForms.Screen.AllScreens[0];
    }

    private static void WriteLog(string message)
    {
        try
        {
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskRegions", "logs");
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, "desktop-grid.log"), $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
        }
        catch
        {
            // Logging must not prevent desktop rendering.
        }
    }
}





