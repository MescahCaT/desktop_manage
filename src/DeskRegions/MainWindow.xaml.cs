using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DeskRegions.Interop;
using DeskRegions.Models;
using DeskRegions.Services;
using WinForms = System.Windows.Forms;

namespace DeskRegions;

public partial class MainWindow : Window
{
    private const string DragPaths = "DeskRegions.Paths";
    private const string DragRegionItemId = "DeskRegions.RegionItemId";
    private const string DragUnassigned = "DeskRegions.Unassigned";
    private readonly RegionService _regions;
    private readonly AppSettingsService _settings;
    private readonly FileOperationService _fileOperations;
    private readonly DesktopHostService _desktopHost;
    private readonly RecoveryAgent _recovery = new();
    private readonly WinForms.NotifyIcon _trayIcon;
    private readonly List<DesktopItem> _desktopItems = [];
    private readonly MonitorLayoutService _monitors = new();
    private readonly Dictionary<Guid, Border> _regionVisuals = [];
    private DesktopItemService? _desktopItemService;
    private HwndSource? _source;
    private bool _closing;
    private int _hotkeyId = 0xD501;
    private uint _taskbarCreatedMessage;
    private RegionLayerMode _currentLayerMode = RegionLayerMode.Bottom;
    private DispatcherTimer? _longPressTimer;
    private bool _createMode;
    private bool _drawingRegion;
    private Point _createStart;
    private Border? _createSelection;
    private Guid? _editingRegionId;
    private Region? _workingRegion;
    private Point _transformStart;
    private Region? _transformOriginal;
    private TransformKind _transformKind;
    private enum TransformKind { None, Move, Resize }

    public MainWindow(RegionService regions, AppSettingsService settings, FileOperationService fileOperations)
    {
        InitializeComponent(); _regions = regions; _settings = settings; _fileOperations = fileOperations; _desktopHost = new DesktopHostService(this); _trayIcon = CreateTrayIcon();
        Loaded += OnLoaded; Closing += OnClosing; AllowDrop = true; Drop += OnDrop; DragOver += OnDragOver;
        DesktopCanvas.PreviewMouseLeftButtonDown += OnCanvasMouseDown; DesktopCanvas.PreviewMouseLeftButtonUp += OnCanvasMouseUp;
        PreviewMouseMove += OnWindowMouseMove; PreviewMouseLeftButtonUp += OnWindowMouseUp;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _source = (HwndSource)PresentationSource.FromVisual(this)!;
        _source.AddHook(WndProc);
        _taskbarCreatedMessage = NativeMethods.RegisterWindowMessage("TaskbarCreated");
        RegisterHotkeys();
        await _recovery.RegisterDesktopOwnershipAsync();

        _currentLayerMode = _regions.Regions.FirstOrDefault()?.LayerMode ?? RegionLayerMode.Bottom;
        _desktopItemService = new DesktopItemService(Dispatcher, RefreshDesktopItems);
        _desktopItemService.StartWatching();
        RefreshDesktopItems();

        if (_settings.Settings.DesktopCaptureEnabled)
        {
            SwitchToDesktopSurface();
            await TryEnableDesktopCaptureAsync();
            _desktopHost.SetLayerMode(_currentLayerMode);
        }
        else
        {
            SwitchToStartupPanel();
        }

        if (_regions.Regions.Count == 0)
        {
            _trayIcon.ShowBalloonTip(4500, "DeskRegions 已启动", "程序已启动，当前未接管桌面。你的桌面图标未被修改。", WinForms.ToolTipIcon.Info);
        }
        else
        {
            _trayIcon.ShowBalloonTip(3000, "DeskRegions 已启动", "桌面区域已恢复。", WinForms.ToolTipIcon.Info);
        }
    }

    private void SwitchToStartupPanel()
    {
        StartupPanel.Visibility = Visibility.Visible;
        DesktopSurface.Visibility = Visibility.Collapsed;
        Visibility = Visibility.Visible;
        ShowInTaskbar = true;
        WindowStyle = WindowStyle.SingleBorderWindow;
    }

    private void SwitchToDesktopSurface()
    {
        StartupPanel.Visibility = Visibility.Collapsed;
        DesktopSurface.Visibility = Visibility.Visible;
        Visibility = Visibility.Visible;
    }

    private void OnCreateRegionButtonClick(object sender, RoutedEventArgs e)
    {
        BeginCreateMode();
    }

    private async void OnOpenSettingsButtonClick(object sender, RoutedEventArgs e)
    {
        await OpenSettingsAsync();
    }

    private async void OnEnableCaptureButtonClick(object sender, RoutedEventArgs e)
    {
        await ResumeCaptureAsync();
    }

    private void OnExitButtonClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
    public void RefreshDesktopItems()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(RefreshDesktopItems); return; }
        _desktopItems.Clear(); _desktopItems.AddRange(_desktopItemService?.Load(_settings.Settings.ShowSystemIcons) ?? []); _regions.RefreshBrokenItemState(); Render();
    }

    private void Render()
    {
        DesktopCanvas.Children.Clear(); _regionVisuals.Clear(); RenderUnassignedItems();
        foreach (var region in _regions.Regions.Where(r => _monitors.IsOnline(r.MonitorId))) RenderRegion(region);
        if (_createSelection is not null && _drawingRegion) DesktopCanvas.Children.Add(_createSelection);
    }

    private void RenderUnassignedItems()
    {
        var assigned = _regions.Items.Select(i => i.SourcePath).ToHashSet(StringComparer.OrdinalIgnoreCase); var unassigned = _desktopItems.Where(i => !assigned.Contains(i.Path)).ToList();
        var screen = WinForms.Screen.PrimaryScreen?.WorkingArea ?? new System.Drawing.Rectangle(0, 0, (int)SystemParameters.PrimaryScreenWidth, (int)SystemParameters.PrimaryScreenHeight);
        var x = screen.Right - SystemParameters.VirtualScreenLeft - 98d; var y = screen.Top - SystemParameters.VirtualScreenTop + 24d;
        foreach (var item in unassigned)
        {
            if (y + 82 > screen.Bottom - SystemParameters.VirtualScreenTop) { y = screen.Top - SystemParameters.VirtualScreenTop + 24; x -= 88; }
            var button = CreateItemButton(item.DisplayName, item.Path, item.SourceType, false, null, true); Canvas.SetLeft(button, x); Canvas.SetTop(button, y); DesktopCanvas.Children.Add(button); y += 82;
        }
    }

    private void RenderRegion(Region region)
    {
        var scale = _settings.Settings.FullyExpandedScale;
        var width = region.DisplayMode == RegionDisplayMode.Collapsed ? 88 : region.DisplayMode == RegionDisplayMode.FullyExpanded ? region.Width * scale : region.Width;
        var height = region.DisplayMode == RegionDisplayMode.Collapsed ? 44 : region.DisplayMode == RegionDisplayMode.FullyExpanded ? region.Height * scale : region.Height;
        var editing = _editingRegionId == region.Id;
        var border = new Border { Width = width, Height = height, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(editing ? 3 : region.Locked ? 1 : 2), BorderBrush = new SolidColorBrush(editing ? Colors.DeepSkyBlue : Colors.White) { Opacity = editing ? .95 : region.Locked ? .22 : .48 }, Background = editing ? CreateGridBrush(region.BackgroundColor, region.BackgroundOpacity) : new SolidColorBrush(ParseColor(region.BackgroundColor)) { Opacity = region.BackgroundOpacity }, Tag = region, AllowDrop = true };
        border.Drop += (_, e) => OnRegionDrop(region, e); border.DragOver += OnDragOver;
        border.PreviewMouseLeftButtonDown += (_, e) => { if (editing && !region.Locked && FindAncestor<Button>(e.OriginalSource as DependencyObject) is null) BeginRegionTransform(region, border, TransformKind.Move, e); };
        border.MouseWheel += (_, e) => { if (region.DisplayMode != RegionDisplayMode.FullyExpanded) { CycleDisplayMode(region); e.Handled = true; } };
        Canvas.SetLeft(border, region.X - SystemParameters.VirtualScreenLeft); Canvas.SetTop(border, region.Y - SystemParameters.VirtualScreenTop);
        var root = new Grid();
        if (region.DisplayMode != RegionDisplayMode.Collapsed)
        {
            if (!string.IsNullOrWhiteSpace(region.DisplayName)) root.Children.Add(new TextBlock { Text = region.DisplayName, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, 8, 52, 0), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Top });
            var scroll = new ScrollViewer { Margin = new Thickness(8, 34, 8, 8), VerticalScrollBarVisibility = region.DisplayMode == RegionDisplayMode.FullyExpanded ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var panel = new UniformGrid { Columns = Math.Max(1, region.GridColumns) }; var items = _regions.GetItems(region.Id);
            if (region.DisplayMode == RegionDisplayMode.Expanded) items = items.Take(Math.Max(1, region.GridColumns * region.GridRows)).ToArray();
            foreach (var item in items)
            {
                var data = _desktopItems.FirstOrDefault(d => string.Equals(d.Path, item.SourcePath, StringComparison.OrdinalIgnoreCase)) ?? new DesktopItem { Path = item.SourcePath, DisplayName = item.DisplayNameOverride ?? DisplayNameForPath(item.SourcePath), SourceType = item.SourceType, ShellIdentifier = item.ShellIdentifier };
                panel.Children.Add(CreateItemButton(item.DisplayNameOverride ?? data.DisplayName, data.Path, item.SourceType, true, item, region.DisplayMode == RegionDisplayMode.FullyExpanded || item.SourceType == ItemSourceType.Folder));
            }
            scroll.Content = panel; root.Children.Add(scroll);
        }
        var anchor = new Button { Content = "⚪", FontSize = 14, Width = 30, Height = 30, Foreground = Brushes.White, Background = Brushes.Transparent, ToolTip = "单击切换；长按右键编辑", Tag = region, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 6, 0) };
        anchor.Click += (_, _) => CycleDisplayMode(region); anchor.PreviewMouseRightButtonDown += (_, e) => { StartLongPress(region); e.Handled = true; }; anchor.PreviewMouseRightButtonUp += (_, e) => { StopLongPress(); e.Handled = true; }; root.Children.Add(anchor);
        if (editing && !region.Locked)
        {
            var grip = new Button { Content = "◢", Width = 26, Height = 26, FontSize = 14, Cursor = Cursors.SizeNWSE, Background = Brushes.DodgerBlue, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, ToolTip = "拖动调整区域大小" };
            grip.PreviewMouseLeftButtonDown += (_, e) => BeginRegionTransform(region, border, TransformKind.Resize, e); root.Children.Add(grip);
        }
        border.Child = root; DesktopCanvas.Children.Add(border); _regionVisuals[region.Id] = border;
    }

    private Button CreateItemButton(string label, string path, ItemSourceType type, bool inRegion, RegionItem? item, bool showName)
    {
        var button = new Button { Width = 78, Height = 76, Tag = (object?)item ?? path, ToolTip = item?.IsBroken == true && _settings.Settings.ShowBrokenReferenceWarnings ? $"失效引用：{path}" : path, AllowDrop = true, Opacity = _currentLayerMode == RegionLayerMode.Top ? .22 : 1 };
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center }; panel.Children.Add(new Image { Width = 34, Height = 34, Margin = new Thickness(0, 2, 0, 2), Source = GetIcon(path, type) });
        if (showName) panel.Children.Add(new TextBlock { Text = label, Foreground = item?.IsBroken == true ? Brushes.OrangeRed : Brushes.White, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 74, FontSize = 11 });
        button.Content = panel;
        if (_currentLayerMode == RegionLayerMode.Top) { button.MouseEnter += (_, _) => button.Opacity = 1; button.MouseLeave += (_, _) => button.Opacity = .22; }
        button.MouseDoubleClick += (_, e) => { OpenItem(path, type); e.Handled = true; };
        Point dragStart = default; button.PreviewMouseLeftButtonDown += (_, e) => dragStart = e.GetPosition(button);
        button.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || Math.Abs(e.GetPosition(button).X - dragStart.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(e.GetPosition(button).Y - dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            var data = new DataObject(); data.SetData(DragPaths, new[] { path }); if (File.Exists(path) || Directory.Exists(path)) data.SetData(DataFormats.FileDrop, new[] { path });
            if (item is not null) data.SetData(DragRegionItemId, item.Id.ToString("D")); else data.SetData(DragUnassigned, true);
            DragDrop.DoDragDrop(button, data, DragDropEffects.Move | DragDropEffects.Copy);
        };
        button.Drop += (_, e) => OnItemDrop(path, type, inRegion, e); if (item is not null) button.ContextMenu = CreateItemContextMenu(item); return button;
    }

    private ContextMenu CreateItemContextMenu(RegionItem item)
    {
        var menu = new ContextMenu(); var relocate = new MenuItem { Header = "重新定位…", IsEnabled = item.IsBroken }; relocate.Click += async (_, _) => await RelocateItemAsync(item);
        var remove = new MenuItem { Header = "移除入口" }; remove.Click += async (_, _) => { await _regions.RemoveItemAsync(item.Id); Render(); };
        menu.Items.Add(relocate); menu.Items.Add(remove); return menu;
    }

    private async Task RelocateItemAsync(RegionItem item)
    {
        string? selected = null;
        if (item.SourceType == ItemSourceType.Folder) { using var dialog = new WinForms.FolderBrowserDialog { Description = "选择入口的新位置" }; if (dialog.ShowDialog() == WinForms.DialogResult.OK) selected = dialog.SelectedPath; }
        else { var dialog = new Microsoft.Win32.OpenFileDialog { Title = "选择入口的新位置", CheckFileExists = true }; if (dialog.ShowDialog(this) == true) selected = dialog.FileName; }
        if (selected is null) return; item.SourcePath = selected; item.IsBroken = false; item.DisplayNameOverride = null; await _regions.UpdateItemAsync(item); RefreshDesktopItems();
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        var paths = GetDroppedPaths(e.Data); if (paths.Length == 0) return;
        var point = ToVirtual(e.GetPosition(DesktopCanvas)); var hit = _regions.Regions.FirstOrDefault(r => point.X >= r.X && point.X <= r.X + r.Width && point.Y >= r.Y && point.Y <= r.Y + r.Height);
        if (hit is null) return; await AddDropToRegionAsync(hit, e.Data, paths); Render(); e.Handled = true;
    }

    private async void OnRegionDrop(Region region, DragEventArgs e)
    {
        var paths = GetDroppedPaths(e.Data); if (paths.Length == 0) return; await AddDropToRegionAsync(region, e.Data, paths); Render(); e.Handled = true;
    }

    private async Task AddDropToRegionAsync(Region region, IDataObject data, string[] paths)
    {
        if (TryGetDraggedRegionItem(data, out var itemId))
        {
            try { await _regions.MoveItemAsync(itemId, region.Id); } catch (Exception ex) { MessageBox.Show(ex.Message, "无法移动入口", MessageBoxButton.OK, MessageBoxImage.Information); }
            return;
        }
        foreach (var path in paths) await AddPathToRegionAsync(path, region);
    }

    private async void OnItemDrop(string targetPath, ItemSourceType targetType, bool targetInRegion, DragEventArgs e)
    {
        var paths = GetDroppedPaths(e.Data).Where(p => !string.Equals(p, targetPath, StringComparison.OrdinalIgnoreCase)).ToArray(); if (paths.Length == 0) return; e.Handled = true;
        if (targetType == ItemSourceType.Folder)
        {
            if (_settings.Settings.FileManagementMode != FileManagementMode.Move) { MessageBox.Show("当前为仅引用模式，不会移动真实文件。请在设置中切换到真实移动模式。", "DeskRegions", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            foreach (var path in paths)
            {
                if (Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase)) { MessageBox.Show("为保护已安装应用，不允许移动可执行文件。", "DeskRegions", MessageBoxButton.OK, MessageBoxImage.Warning); continue; }
                try { await _fileOperations.MoveFileAsync(path, targetPath); if (TryGetDraggedRegionItem(e.Data, out var itemId)) await _regions.RemoveItemAsync(itemId); }
                catch (Exception ex) { MessageBox.Show(ex.Message, "移动失败", MessageBoxButton.OK, MessageBoxImage.Error); }
            }
            RefreshDesktopItems(); return;
        }
        if (!targetInRegion && e.Data.GetDataPresent(DragUnassigned)) await CreateRegionFromOverlappingItemsAsync(paths.Append(targetPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), e.GetPosition(DesktopCanvas));
    }

    private async Task CreateRegionFromOverlappingItemsAsync(string[] paths, Point localPoint)
    {
        if (paths.Length < 2) return;
        var columns = Math.Min(4, paths.Length); var rows = (int)Math.Ceiling(paths.Length / (double)columns); var point = ToVirtual(localPoint);
        var region = await _regions.CreateRegionAsync(new Region { X = point.X - 40, Y = point.Y - 30, MonitorId = _monitors.MonitorAt(point.X, point.Y), GridColumns = columns, GridRows = rows, Width = columns * 82 + 20, Height = rows * 82 + 46, BackgroundColor = _settings.Settings.ThemeColor });
        foreach (var path in paths) await AddPathToRegionAsync(path, region); Render();
    }

    private async Task AddPathToRegionAsync(string path, Region region)
    {
        var desktopItem = _desktopItems.FirstOrDefault(d => string.Equals(d.Path, path, StringComparison.OrdinalIgnoreCase));
        var sourceType = desktopItem?.SourceType ?? (Directory.Exists(path) ? ItemSourceType.Folder : Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(path).Equals(".url", StringComparison.OrdinalIgnoreCase) ? ItemSourceType.Shortcut : ItemSourceType.File);
        try
        {
            var before = region.RegionType;
            await _regions.AddItemAsync(new RegionItem { RegionId = region.Id, SourceType = sourceType, SourcePath = path, ShellIdentifier = desktopItem?.ShellIdentifier });
            var after = _regions.FindRegion(region.Id);
            if (before == RegionType.Normal && after?.RegionType == RegionType.Folder && !_settings.Settings.FolderRegionConversionNoticeShown)
            {
                _settings.Settings.FolderRegionConversionNoticeShown = true;
                await _settings.SaveAsync();
                MessageBox.Show("连续加入多个文件夹后，该区域已转为文件夹区域；文件夹区域只允许放置文件夹。", "区域类型已转换", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "无法放入区域", MessageBoxButton.OK, MessageBoxImage.Information); }
    }

    private async void CycleDisplayMode(Region region)
    {
        region.DisplayMode = region.DisplayMode switch { RegionDisplayMode.Collapsed => RegionDisplayMode.Expanded, RegionDisplayMode.Expanded => RegionDisplayMode.FullyExpanded, _ => RegionDisplayMode.Collapsed };
        try { await _regions.UpdateRegionAsync(region); Render(); } catch (Exception ex) { MessageBox.Show(ex.Message, "状态保存失败", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void StartLongPress(Region region)
    {
        StopLongPress(); _longPressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(_settings.Settings.LongPressMilliseconds) };
        _longPressTimer.Tick += (_, _) => { StopLongPress(); OpenRegionEditor(region); }; _longPressTimer.Start();
    }
    private void StopLongPress() { _longPressTimer?.Stop(); _longPressTimer = null; }

    private async void OpenRegionEditor(Region region)
    {
        var edited = region.Clone(); var editor = new RegionEditorWindow(edited) { Owner = this }; if (editor.ShowDialog() != true) return;
        if (editor.DeleteRequested) { await DeleteRegionWithPromptAsync(region); return; }
        try { await _regions.UpdateRegionAsync(edited); _currentLayerMode = edited.LayerMode; _desktopHost.SetLayerMode(_currentLayerMode); _editingRegionId = editor.EnterDesktopEditMode && !edited.Locked ? edited.Id : null; Render(); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "区域保存失败", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async Task DeleteRegionWithPromptAsync(Region region)
    {
        var items = _regions.GetItems(region.Id); var dialog = new DeleteRegionWindow(items.Count) { Owner = this }; if (dialog.ShowDialog() != true) return;
        try
        {
            if (dialog.SelectedMode == RegionDeleteMode.RecycleRealContent)
            {
                var real = items.Where(i => i.SourceType is not (ItemSourceType.ThisPc or ItemSourceType.RecycleBin or ItemSourceType.UserFolder or ItemSourceType.Network)).Select(i => i.SourcePath).Where(p => File.Exists(p) || Directory.Exists(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                var fileCount = real.Count(File.Exists); var folderCount = real.Count(Directory.Exists);
                if (MessageBox.Show($"将 {fileCount} 个文件和 {folderCount} 个文件夹移入 Windows 回收站？\n此操作不会永久删除。", "二次确认", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                await _fileOperations.MoveToRecycleBinAsync(real);
            }
            else if (dialog.SelectedMode == RegionDeleteMode.ReturnToDesktop) await MoveItemsToDesktopWithRollbackAsync(items);
            await _regions.DeleteRegionAsync(region.Id); if (_editingRegionId == region.Id) _editingRegionId = null; RefreshDesktopItems();
        }
        catch (Exception ex) { MessageBox.Show($"删除流程未完成，区域数据已保留。\n{ex.Message}", "删除失败", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async Task MoveItemsToDesktopWithRollbackAsync(IReadOnlyList<RegionItem> items)
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var candidates = items.Where(i => i.SourceType is not (ItemSourceType.ThisPc or ItemSourceType.RecycleBin or ItemSourceType.UserFolder or ItemSourceType.Network)).Select(i => i.SourcePath).Where(p => File.Exists(p) || Directory.Exists(p)).Distinct(StringComparer.OrdinalIgnoreCase).Where(p => !string.Equals(Path.GetDirectoryName(p), desktop, StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (var path in candidates)
        {
            var target = Path.Combine(desktop, Path.GetFileName(path)); if (File.Exists(target) || Directory.Exists(target)) throw new IOException($"桌面已存在同名项目：{Path.GetFileName(path)}");
            if (Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("为保护应用本体，不允许把 .exe 移到桌面；请先移除该入口。");
        }
        var moved = new List<(string Source, string Target)>();
        try { foreach (var source in candidates) { var target = Path.Combine(desktop, Path.GetFileName(source)); await _fileOperations.MoveFileAsync(source, desktop); moved.Add((source, target)); } }
        catch
        {
            foreach (var pair in moved.AsEnumerable().Reverse()) { try { if (Directory.Exists(pair.Target)) Directory.Move(pair.Target, pair.Source); else if (File.Exists(pair.Target)) File.Move(pair.Target, pair.Source); } catch { } }
            throw;
        }
    }

    private void OpenItem(string path, ItemSourceType type)
    {
        try
        {
            if (type is ItemSourceType.ThisPc or ItemSourceType.RecycleBin or ItemSourceType.Network || path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true });
            else Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { MessageBox.Show($"无法打开项目：{ex.Message}", "DeskRegions", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void BeginCreateMode()
    {
        // Reference-only mode is usable without desktop takeover. The user
        // draws inside the visible DeskRegions window and can add desktop
        // paths by drag-and-drop; takeover is an optional enhancement.
        if (!_settings.Settings.DesktopCaptureEnabled)
        {
            SwitchToDesktopSurface();
        }
        else
        {
            _desktopHost.SetLayerMode(RegionLayerMode.Top);
        }

        _editingRegionId = null;
        _createMode = true;
        _drawingRegion = false;
        Cursor = Cursors.Cross;
        ShowHint("创建模式：在窗口空白处按住左键拖出矩形；按 Esc 取消。", 0);
        Activate();
        Focus();
        await Task.CompletedTask;
    }
    private void OnCanvasMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_createMode && FindAncestor<Button>(e.OriginalSource as DependencyObject) is null)
        {
            _drawingRegion = true; _createStart = e.GetPosition(DesktopCanvas);
            _createSelection = new Border { BorderBrush = Brushes.DeepSkyBlue, BorderThickness = new Thickness(2), Background = new SolidColorBrush(Colors.DeepSkyBlue) { Opacity = .18 }, IsHitTestVisible = false };
            Canvas.SetLeft(_createSelection, _createStart.X); Canvas.SetTop(_createSelection, _createStart.Y); DesktopCanvas.Children.Add(_createSelection); DesktopCanvas.CaptureMouse(); e.Handled = true; return;
        }
        if (_editingRegionId is not null && FindAncestor<Border>(e.OriginalSource as DependencyObject, b => b.Tag is Region) is null) { _editingRegionId = null; Render(); }
    }

    private async void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_drawingRegion || _createSelection is null) return;
        var end = e.GetPosition(DesktopCanvas); _drawingRegion = false; _createMode = false; Cursor = Cursors.Arrow; DesktopCanvas.ReleaseMouseCapture(); HintBanner.Visibility = Visibility.Collapsed;
        var left = Math.Min(_createStart.X, end.X); var top = Math.Min(_createStart.Y, end.Y); var width = Math.Abs(end.X - _createStart.X); var height = Math.Abs(end.Y - _createStart.Y); _createSelection = null;
        if (width < 48 || height < 40) { Render(); return; }
        var point = ToVirtual(new Point(left, top)); var columns = Math.Max(1, (int)Math.Round(width / 82)); var rows = Math.Max(1, (int)Math.Round(height / 82));
        try
        {
            var region = await _regions.CreateRegionAsync(new Region { X = point.X, Y = point.Y, Width = Math.Max(120, columns * 82 + 20), Height = Math.Max(80, rows * 82 + 46), GridColumns = columns, GridRows = rows, MonitorId = _monitors.MonitorAt(point.X, point.Y), BackgroundColor = _settings.Settings.ThemeColor });
            _editingRegionId = region.Id; Render();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "创建区域失败", MessageBoxButton.OK, MessageBoxImage.Error); Render(); }
        e.Handled = true;
    }

    private void OnWindowMouseMove(object sender, MouseEventArgs e)
    {
        if (_drawingRegion && _createSelection is not null)
        {
            var point = e.GetPosition(DesktopCanvas); var left = Math.Min(_createStart.X, point.X); var top = Math.Min(_createStart.Y, point.Y); Canvas.SetLeft(_createSelection, left); Canvas.SetTop(_createSelection, top); _createSelection.Width = Math.Abs(point.X - _createStart.X); _createSelection.Height = Math.Abs(point.Y - _createStart.Y); return;
        }
        if (_transformKind == TransformKind.None || _workingRegion is null || _transformOriginal is null || !_regionVisuals.TryGetValue(_workingRegion.Id, out var visual)) return;
        var now = e.GetPosition(DesktopCanvas); var dx = now.X - _transformStart.X; var dy = now.Y - _transformStart.Y;
        if (_transformKind == TransformKind.Move) { _workingRegion.X = _transformOriginal.X + dx; _workingRegion.Y = _transformOriginal.Y + dy; Canvas.SetLeft(visual, _workingRegion.X - SystemParameters.VirtualScreenLeft); Canvas.SetTop(visual, _workingRegion.Y - SystemParameters.VirtualScreenTop); }
        else { _workingRegion.Width = Math.Max(120, _transformOriginal.Width + dx); _workingRegion.Height = Math.Max(80, _transformOriginal.Height + dy); visual.Width = _workingRegion.Width; visual.Height = _workingRegion.Height; }
    }

    private void BeginRegionTransform(Region region, Border visual, TransformKind kind, MouseButtonEventArgs e)
    {
        if (region.Locked) return; _workingRegion = region.Clone(); _transformOriginal = region.Clone(); _transformStart = e.GetPosition(DesktopCanvas); _transformKind = kind; DesktopCanvas.CaptureMouse(); e.Handled = true;
    }

    private async void OnWindowMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_transformKind == TransformKind.None || _workingRegion is null) return;
        DesktopCanvas.ReleaseMouseCapture(); var candidate = _workingRegion;
        if (_transformKind == TransformKind.Resize)
        {
            candidate.GridColumns = Math.Max(1, (int)Math.Round((candidate.Width - 20) / 82)); candidate.GridRows = Math.Max(1, (int)Math.Round((candidate.Height - 46) / 82)); candidate.Width = Math.Max(120, candidate.GridColumns * 82 + 20); candidate.Height = Math.Max(80, candidate.GridRows * 82 + 46);
        }
        else candidate.MonitorId = _monitors.MonitorAt(candidate.X + candidate.Width / 2, candidate.Y + candidate.Height / 2);
        _transformKind = TransformKind.None; _workingRegion = null; _transformOriginal = null;
        try { await _regions.UpdateRegionAsync(candidate); } catch (Exception ex) { MessageBox.Show(ex.Message, "区域位置保存失败", MessageBoxButton.OK, MessageBoxImage.Error); }
        Render(); e.Handled = true;
    }

    private void OnDragOver(object sender, DragEventArgs e) { e.Effects = GetDroppedPaths(e.Data).Length > 0 ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; }

    private void RegisterHotkeys()
    {
        var handle = new WindowInteropHelper(this).Handle; RegisterHotkey(handle, _hotkeyId, _settings.Settings.CreateRegionHotkey); RegisterHotkey(handle, _hotkeyId + 1, _settings.Settings.ToggleRegionHotkey); RegisterHotkey(handle, _hotkeyId + 2, _settings.Settings.ToggleLayerHotkey);
    }
    private static void RegisterHotkey(IntPtr handle, int id, string text) { if (HotkeyParser.TryParse(text, out var modifiers, out var key)) NativeMethods.RegisterHotKey(handle, id, modifiers, key); }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            if (wParam.ToInt32() == _hotkeyId) BeginCreateMode(); else if (wParam.ToInt32() == _hotkeyId + 1) foreach (var region in _regions.Regions) CycleDisplayMode(region); else if (wParam.ToInt32() == _hotkeyId + 2) _ = ToggleLayerAsync();
            handled = true;
        }
        else if (_taskbarCreatedMessage != 0 && msg == _taskbarCreatedMessage) { if (_settings.Settings.DesktopCaptureEnabled) _ = ReattachAfterExplorerRestartAsync(); }
        else if (msg == NativeMethods.WM_NCHITTEST && _currentLayerMode == RegionLayerMode.Top && !_createMode && _editingRegionId is null)
        {
            var point = new NativeMethods.POINT { X = unchecked((short)(long)lParam), Y = unchecked((short)((long)lParam >> 16)) }; NativeMethods.ScreenToClient(hwnd, ref point);
            var hit = InputHitTest(new Point(point.X, point.Y)) as DependencyObject;
            if (FindAncestor<Button>(hit) is null && FindAncestor<ContextMenu>(hit) is null) { handled = true; return new IntPtr(NativeMethods.HTTRANSPARENT); }
        }
        return IntPtr.Zero;
    }

    private async Task ReattachAfterExplorerRestartAsync()
    {
        await Task.Delay(1200); try { await _desktopHost.ReattachAfterExplorerRestartAsync(); _desktopHost.SetLayerMode(_currentLayerMode); RefreshDesktopItems(); } catch { }
    }

    private WinForms.NotifyIcon CreateTrayIcon()
    {
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("创建区域", null, (_, _) => Dispatcher.Invoke(BeginCreateMode)); menu.Items.Add("显示/隐藏所有区域", null, (_, _) => Dispatcher.Invoke(() => Visibility = Visibility == Visibility.Visible ? Visibility.Hidden : Visibility.Visible)); menu.Items.Add("切换顶层/底层", null, (_, _) => Dispatcher.Invoke(() => _ = ToggleLayerAsync()));
        menu.Items.Add(new WinForms.ToolStripSeparator()); menu.Items.Add("暂停桌面接管", null, (_, _) => Dispatcher.Invoke(() => _ = PauseCaptureAsync())); menu.Items.Add("重新接管桌面", null, (_, _) => Dispatcher.Invoke(() => _ = ResumeCaptureAsync())); menu.Items.Add("刷新桌面项目", null, (_, _) => Dispatcher.Invoke(RefreshDesktopItems)); menu.Items.Add("恢复离线显示器布局", null, (_, _) => Dispatcher.Invoke(() => _ = RestoreOfflineLayoutsAsync())); menu.Items.Add("设置", null, (_, _) => Dispatcher.Invoke(() => _ = OpenSettingsAsync()));
        menu.Items.Add(new WinForms.ToolStripSeparator()); menu.Items.Add("退出并恢复 Windows 桌面", null, (_, _) => Dispatcher.Invoke(Close));
        return new WinForms.NotifyIcon { Icon = System.Drawing.SystemIcons.Application, Visible = true, Text = "DeskRegions", ContextMenuStrip = menu };
    }

    private async Task OpenSettingsAsync()
    {
        var wasCapture = _settings.Settings.DesktopCaptureEnabled; var window = new SettingsWindow(_settings) { Owner = this }; if (window.ShowDialog() != true) return;
        UnregisterHotkeys(); RegisterHotkeys();
        if (wasCapture != _settings.Settings.DesktopCaptureEnabled)
        {
            if (_settings.Settings.DesktopCaptureEnabled) await TryEnableDesktopCaptureAsync();
            else { await _desktopHost.DetachAsync(); SwitchToStartupPanel(); }
        }
        RefreshDesktopItems();
    }

    private async Task PauseCaptureAsync()
    {
        await _desktopHost.DetachAsync();
        _settings.Settings.DesktopCaptureEnabled = false;
        await _settings.SaveAsync();
        SwitchToStartupPanel();
        _trayIcon.ShowBalloonTip(3500, "Desktop takeover paused", "Windows desktop icons have been restored.", WinForms.ToolTipIcon.Info);
    }

    private async Task ResumeCaptureAsync()
    {
        var confirmation = MessageBox.Show(
            "Desktop takeover is experimental. It will hide native Windows desktop icons and render them through DeskRegions.\n\nIf rendering fails, run Restore-Windows-Desktop.cmd from the project folder.\n\nContinue?",
            "Confirm desktop takeover",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        if (confirmation != MessageBoxResult.Yes) return;

        _settings.Settings.DesktopCaptureAcknowledged = true;
        _settings.Settings.DesktopCaptureEnabled = true;
        await _settings.SaveAsync();
        await TryEnableDesktopCaptureAsync();
    }

    private async Task<bool> TryEnableDesktopCaptureAsync()
    {
        Visibility = Visibility.Visible;
        try
        {
            await _desktopHost.AttachAsync();
            SwitchToDesktopSurface();
            _desktopHost.SetLayerMode(_currentLayerMode);
            RefreshDesktopItems();
            return true;
        }
        catch (Exception ex)
        {
            try { await _desktopHost.DetachAsync(); } catch { }
            _settings.Settings.DesktopCaptureEnabled = false;
            try { await _settings.SaveAsync(); } catch { }
            SwitchToStartupPanel();
            MessageBox.Show($"Desktop takeover failed. Native Windows desktop icons were restored.\n\n{ex.Message}", "DeskRegions safety rollback", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }
    private async Task ToggleLayerAsync() { _currentLayerMode = _currentLayerMode == RegionLayerMode.Top ? RegionLayerMode.Bottom : RegionLayerMode.Top; foreach (var region in _regions.Regions) { region.LayerMode = _currentLayerMode; await _regions.UpdateRegionAsync(region); } _desktopHost.SetLayerMode(_currentLayerMode); Render(); }

    private async Task RestoreOfflineLayoutsAsync()
    {
        var offline = _monitors.OfflineRegions(_regions.Regions); if (offline.Count == 0) { MessageBox.Show("没有待恢复的离线显示器区域。", "DeskRegions", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (MessageBox.Show($"发现 {offline.Count} 个离线区域。是否将它们恢复到主显示器？", "恢复布局", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var primary = WinForms.Screen.PrimaryScreen?.WorkingArea ?? new System.Drawing.Rectangle(0, 0, 1920, 1080); var index = 0;
        foreach (var region in offline) { region.MonitorId = _monitors.PrimaryMonitorId; region.X = primary.Left + 32 + (index % 4) * 240; region.Y = primary.Top + 32 + (index / 4) * 190; await _regions.UpdateRegionAsync(region); index++; } Render();
    }

    private async void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_closing) return; e.Cancel = true; _closing = true; StopLongPress(); UnregisterHotkeys(); _desktopItemService?.Dispose(); _trayIcon.Visible = false; _trayIcon.Dispose();
        await _desktopHost.DetachAsync(); await _recovery.RestoreNativeDesktopAsync(); _recovery.Dispose(); e.Cancel = false; Close();
    }

    private void UnregisterHotkeys()
    {
        var handle = new WindowInteropHelper(this).Handle; NativeMethods.UnregisterHotKey(handle, _hotkeyId); NativeMethods.UnregisterHotKey(handle, _hotkeyId + 1); NativeMethods.UnregisterHotKey(handle, _hotkeyId + 2);
    }

    private void ShowHint(string text, int seconds)
    {
        if (HintBanner.Child is TextBlock block) block.Text = text; HintBanner.Visibility = Visibility.Visible; if (seconds <= 0) return;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) }; timer.Tick += (_, _) => { HintBanner.Visibility = Visibility.Collapsed; timer.Stop(); }; timer.Start();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _createMode) { _createMode = false; _drawingRegion = false; _createSelection = null; Cursor = Cursors.Arrow; DesktopCanvas.ReleaseMouseCapture(); HintBanner.Visibility = Visibility.Collapsed; Render(); e.Handled = true; return; }
        base.OnKeyDown(e);
    }

    private static string[] GetDroppedPaths(IDataObject data)
    {
        if (data.GetDataPresent(DragPaths) && data.GetData(DragPaths) is string[] custom) return custom;
        return data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files ? files : [];
    }
    private static bool TryGetDraggedRegionItem(IDataObject data, out Guid id) => Guid.TryParse(data.GetDataPresent(DragRegionItemId) ? data.GetData(DragRegionItemId)?.ToString() : null, out id);
    private static Point ToVirtual(Point local) => new(local.X + SystemParameters.VirtualScreenLeft, local.Y + SystemParameters.VirtualScreenTop);
    private static string DisplayNameForPath(string path) => path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ? path : Path.GetFileNameWithoutExtension(path);

    private static T? FindAncestor<T>(DependencyObject? source, Func<T, bool>? predicate = null) where T : DependencyObject
    {
        while (source is not null)
        {
            if (source is T typed && (predicate is null || predicate(typed))) return typed;
            source = source is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
        }
        return null;
    }

    private static Brush CreateGridBrush(string color, double opacity)
    {
        var line = new GeometryDrawing(new SolidColorBrush(ParseColor(color)) { Opacity = opacity }, new Pen(new SolidColorBrush(Colors.White) { Opacity = .22 }, 1), new RectangleGeometry(new Rect(0, 0, 16, 16)));
        return new DrawingBrush(line) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 16, 16), ViewportUnits = BrushMappingMode.Absolute };
    }
    private static Color ParseColor(string value) { try { return (Color)ColorConverter.ConvertFromString(value)!; } catch { return Color.FromRgb(51, 65, 85); } }

    private static ImageSource GetIcon(string path, ItemSourceType type)
    {
        if (type == ItemSourceType.ThisPc) return EmojiIcon("🖥️"); if (type == ItemSourceType.RecycleBin) return EmojiIcon("🗑️"); if (type == ItemSourceType.Network) return EmojiIcon("🌐"); if (type == ItemSourceType.UserFolder) return EmojiIcon("👤");
        try { using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path); if (icon is null) return EmojiIcon(type == ItemSourceType.Folder ? "📁" : "📄"); return Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(34, 34)); }
        catch { return EmojiIcon(type == ItemSourceType.Folder ? "📁" : "📄"); }
    }
    private static ImageSource EmojiIcon(string emoji)
    {
        var text = new TextBlock { Text = emoji, FontSize = 28 }; text.Measure(new Size(40, 40)); text.Arrange(new Rect(0, 0, 40, 40)); var bitmap = new RenderTargetBitmap(40, 40, 96, 96, PixelFormats.Pbgra32); bitmap.Render(text); return bitmap;
    }
}










