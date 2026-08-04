using System;
using System.Collections.Generic;
using System.Linq;
using DeskRegions.Models;
using WinForms = System.Windows.Forms;

namespace DeskRegions.Services;

public sealed class MonitorLayoutService
{
    public IReadOnlyList<string> OnlineMonitorIds => WinForms.Screen.AllScreens.Select(s => s.DeviceName).ToArray();
    public string PrimaryMonitorId => WinForms.Screen.PrimaryScreen?.DeviceName ?? "PRIMARY";

    public string MonitorAt(double virtualX, double virtualY)
    {
        var point = new System.Drawing.Point((int)Math.Round(virtualX), (int)Math.Round(virtualY));
        return WinForms.Screen.FromPoint(point).DeviceName;
    }

    public bool IsOnline(string monitorId)
    {
        if (string.Equals(monitorId, "PRIMARY", StringComparison.OrdinalIgnoreCase)) return true;
        return OnlineMonitorIds.Contains(monitorId, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<Region> OfflineRegions(IEnumerable<Region> regions) => regions.Where(r => !IsOnline(r.MonitorId)).ToArray();
}
