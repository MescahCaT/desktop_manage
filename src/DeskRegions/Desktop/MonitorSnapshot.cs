using System;
using System.Collections.Generic;
using System.Linq;
using WinForms = System.Windows.Forms;

namespace DeskRegions.Desktop;

public static class MonitorSnapshot
{
    public static string Capture() => Capture(
        WinForms.Screen.AllScreens.Select(screen => (
            screen.DeviceName,
            screen.Bounds.Left,
            screen.Bounds.Top,
            screen.Bounds.Width,
            screen.Bounds.Height)));

    public static string Capture(
        IEnumerable<(string DeviceName, int Left, int Top, int Width, int Height)> monitors) =>
        string.Join(
            ";",
            monitors
                .OrderBy(monitor => monitor.DeviceName, StringComparer.Ordinal)
                .ThenBy(monitor => monitor.Left)
                .ThenBy(monitor => monitor.Top)
                .ThenBy(monitor => monitor.Width)
                .ThenBy(monitor => monitor.Height)
                .Select(monitor =>
                    $"{monitor.DeviceName}|{monitor.Left}|{monitor.Top}|{monitor.Width}|{monitor.Height}"));

    public static bool ShouldRebuild(string? previous, string current) =>
        !string.Equals(previous, current, StringComparison.Ordinal);
}