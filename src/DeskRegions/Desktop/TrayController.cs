using System;
using System.Threading.Tasks;
using System.Windows.Threading;
using DeskRegions.Models;
using DeskRegions.Services;
using WinForms = System.Windows.Forms;

namespace DeskRegions.Desktop;

public sealed class TrayController : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly RegionService _regions;
    private readonly Action _createRegion;
    private readonly Func<Task> _openSettings;
    private readonly Func<Region, Task> _editRegion;
    private readonly Action<Region> _moveResize;
    private readonly Func<Task> _exit;
    private readonly WinForms.NotifyIcon _icon;
    private readonly WinForms.ContextMenuStrip _menu;

    public TrayController(
        Dispatcher dispatcher,
        RegionService regions,
        Action createRegion,
        Func<Task> openSettings,
        Func<Region, Task> editRegion,
        Action<Region> moveResize,
        Func<Task> exit)
    {
        _dispatcher = dispatcher;
        _regions = regions;
        _createRegion = createRegion;
        _openSettings = openSettings;
        _editRegion = editRegion;
        _moveResize = moveResize;
        _exit = exit;

        _menu = new WinForms.ContextMenuStrip();
        _menu.Opening += (_, _) => RebuildMenu();
        _icon = new WinForms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Text = "DeskRegions",
            Visible = true,
            ContextMenuStrip = _menu
        };
        _icon.DoubleClick += (_, _) => ShowRunningNotice();
        RebuildMenu();
    }

    public void ShowRunningNotice()
    {
        _icon.BalloonTipTitle = "DeskRegions 正在运行";
        _icon.BalloonTipText = "右键托盘图标可创建区域、编辑区域或打开全局设置。";
        _icon.BalloonTipIcon = WinForms.ToolTipIcon.Info;
        _icon.ShowBalloonTip(3000);
    }

    public void ShowNotice(string title, string text, WinForms.ToolTipIcon icon = WinForms.ToolTipIcon.Info)
    {
        _icon.BalloonTipTitle = title;
        _icon.BalloonTipText = text;
        _icon.BalloonTipIcon = icon;
        _icon.ShowBalloonTip(3000);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
    }

    private void RebuildMenu()
    {
        _menu.Items.Clear();
        _menu.Items.Add("创建区域", null, (_, _) => Dispatch(_createRegion));

        var regionsMenu = new WinForms.ToolStripMenuItem("区域列表");
        var regions = _regions.Regions;
        if (regions.Count == 0)
        {
            regionsMenu.DropDownItems.Add(new WinForms.ToolStripMenuItem("暂无区域") { Enabled = false });
        }
        else
        {
            foreach (var region in regions)
            {
                var label = string.IsNullOrWhiteSpace(region.DisplayName) ? $"区域 {region.Id.ToString("N")[..6]}" : region.DisplayName;
                var regionMenu = new WinForms.ToolStripMenuItem(label);
                regionMenu.DropDownItems.Add("设置…", null, (_, _) => DispatchAsync(() => _editRegion(region)));
                regionMenu.DropDownItems.Add("移动/缩放", null, (_, _) => Dispatch(() => _moveResize(region)));
                regionsMenu.DropDownItems.Add(regionMenu);
            }
        }
        _menu.Items.Add(regionsMenu);

        _menu.Items.Add(new WinForms.ToolStripSeparator());
        _menu.Items.Add("全局设置…", null, (_, _) => DispatchAsync(_openSettings));
        _menu.Items.Add(new WinForms.ToolStripSeparator());
        _menu.Items.Add("退出", null, (_, _) => DispatchAsync(_exit));
    }

    private void Dispatch(Action action) => _dispatcher.BeginInvoke(action);

    private void DispatchAsync(Func<Task> action) => _dispatcher.BeginInvoke(new Action(async () => await action()));
}
