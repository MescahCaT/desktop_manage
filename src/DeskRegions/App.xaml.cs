using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using DeskRegions.Desktop;
using DeskRegions.Interop;
using DeskRegions.Models;
using DeskRegions.Services;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace DeskRegions;

public partial class App : Application
{
    private const string InstanceMutexName = "Local\\DeskRegions.SingleInstance";
    private const string ActivationEventName = "Local\\DeskRegions.Activate";
    private const string ShutdownEventName = "Local\\DeskRegions.Shutdown";
    private const int CreateRegionHotkeyId = 0xD501;
    private static readonly TimeSpan DisplaySettingsDebounceInterval = TimeSpan.FromMilliseconds(500);
    private static readonly string LogDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DeskRegions",
        "logs");

    public static DatabaseService Database { get; } = new();
    public static DesktopGridService DesktopGrid { get; } = new();
    public static RegionService Regions { get; } = new(Database, DesktopGrid);
    public static AppSettingsService Settings { get; } = new(Database);

    private readonly EditSessionState _editState = new();
    private readonly RecoveryAgent _recovery = new();
    private readonly FileOperationService _fileOperations = new(Database);
    private readonly Dictionary<string, RegionLayerWindow> _layers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, EditOverlayWindow> _overlays = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _layerFailureLogGate = new();
    private readonly DispatcherTimer _displaySettingsDebounceTimer;
    private string? _layerFailureSignature;
    private string? _layerFailureLogPath;
    private int _layerFailureRepeatCount;
    private string? _lastMonitorSnapshot;
    private int _rebuildCount;
    private int _rebuildSkippedCount;
    private Mutex? _instanceMutex;
    private EventWaitHandle? _activationEvent;
    private RegisteredWaitHandle? _activationRegistration;
    private EventWaitHandle? _shutdownEvent;
    private RegisteredWaitHandle? _shutdownRegistration;
    private HwndSource? _messageSource;
    private TrayController? _tray;
    private bool _ownsInstanceMutex;
    private bool _safeMode;
    private bool _cleanupStarted;
    private bool _shutdownSignalOnly;
    private uint _taskbarCreatedMessage;

    public App()
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        _displaySettingsDebounceTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = DisplaySettingsDebounceInterval
        };
        _displaySettingsDebounceTimer.Tick += OnDisplaySettingsDebounceTick;
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (StartupArguments.IsShutdownRequest(e.Args))
        {
            _shutdownSignalOnly = true;
            SignalShutdownRequest();
            Shutdown(0);
            return;
        }

        if (StartupArguments.IsRuntimeCheck(e.Args))
        {
            Shutdown(0);
            return;
        }

        _instanceMutex = new Mutex(true, InstanceMutexName, out _ownsInstanceMutex);
        _activationEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivationEventName);
        if (!_ownsInstanceMutex)
        {
            _activationEvent.Set();
            Shutdown(0);
            return;
        }

        try
        {
            _safeMode = StartupArguments.IsSafeMode(e.Args);
            _activationRegistration = ThreadPool.RegisterWaitForSingleObject(
                _activationEvent,
                OnActivationEvent,
                null,
                Timeout.Infinite,
                executeOnlyOnce: false);
            _shutdownEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShutdownEventName);
            _shutdownRegistration = ThreadPool.RegisterWaitForSingleObject(
                _shutdownEvent,
                OnShutdownEvent,
                null,
                Timeout.Infinite,
                executeOnlyOnce: false);

            await Regions.InitializeAsync();
            await Settings.InitializeAsync();

            CreateMessageSource();
            _tray = new TrayController(
                Dispatcher,
                Regions,
                BeginCreateMode,
                OpenSettingsAsync,
                OpenRegionEditorAsync,
                BeginMoveResize,
                RequestExitAsync);
            RegisterCreateHotkey();
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            var initialSnapshot = MonitorSnapshot.Capture();
            if (BuildRegionLayers()) _lastMonitorSnapshot = initialSnapshot;
            await _recovery.RegisterDesktopOwnershipAsync();
            ShowRunningNotice();
        }
        catch (Exception exception)
        {
            await HandleFatalExceptionAsync("应用启动失败", exception);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_shutdownSignalOnly)
        {
            base.OnExit(e);
            return;
        }

        FlushLayerAttachmentFailureSummary();
        WriteRebuildSummary();
        _displaySettingsDebounceTimer.Stop();
        _displaySettingsDebounceTimer.Tick -= OnDisplaySettingsDebounceTick;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _activationRegistration?.Unregister(null);
        _activationRegistration = null;
        _activationEvent?.Dispose();
        _activationEvent = null;
        _shutdownRegistration?.Unregister(null);
        _shutdownRegistration = null;
        _shutdownEvent?.Dispose();
        _shutdownEvent = null;
        if (_ownsInstanceMutex) _instanceMutex?.ReleaseMutex();
        _instanceMutex?.Dispose();
        _instanceMutex = null;
        base.OnExit(e);
    }

    private void CreateMessageSource()
    {
        var parameters = new HwndSourceParameters("DeskRegions.MessageWindow")
        {
            Width = 0,
            Height = 0,
            PositionX = -32000,
            PositionY = -32000,
            WindowStyle = NativeMethods.WS_POPUP,
            ExtendedWindowStyle = NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE
        };
        _messageSource = new HwndSource(parameters);
        _messageSource.AddHook(MessageWindowProc);
        _taskbarCreatedMessage = NativeMethods.RegisterWindowMessage("TaskbarCreated");
    }

    private bool BuildRegionLayers()
    {
        _rebuildCount++;
        var allLayersBuilt = true;
        foreach (var screen in WinForms.Screen.AllScreens)
        {
            RegionLayerWindow? layer = null;
            try
            {
                layer = new RegionLayerWindow(
                    screen,
                    Regions,
                    Settings,
                    DesktopGrid,
                    _editState,
                    _safeMode,
                    () => _cleanupStarted,
                    exception => HandleLayerAttachmentFailure(screen.DeviceName, exception));
                layer.ShowLayer();
                _layers[screen.DeviceName] = layer;
            }
            catch (Exception exception)
            {
                allLayersBuilt = false;
                if (layer is not null)
                {
                    try { layer.CloseLayer(); }
                    catch { /* The failed layer is not retained or retried. */ }
                }
                HandleLayerAttachmentFailure(screen.DeviceName, exception);
            }
        }
        return allLayersBuilt;
    }

    private void RebuildRegionLayers()
    {
        if (_cleanupStarted) return;

        var currentSnapshot = MonitorSnapshot.Capture();
        if (!MonitorSnapshot.ShouldRebuild(_lastMonitorSnapshot, currentSnapshot))
        {
            _rebuildSkippedCount++;
            return;
        }

        _editState.End();
        foreach (var overlay in _overlays.Values) overlay.CloseOverlay();
        _overlays.Clear();
        foreach (var layer in _layers.Values) layer.CloseLayer();
        _layers.Clear();
        DesktopGrid.Invalidate();
        if (BuildRegionLayers()) _lastMonitorSnapshot = currentSnapshot;
    }

    private void RefreshRegionLayers()
    {
        foreach (var layer in _layers.Values) layer.Refresh();
    }

    private void BeginCreateMode()
    {
        if (_cleanupStarted) return;
        var screen = ScreenAtCursor();
        GetOverlay(screen).BeginCreating();
    }

    private void BeginMoveResize(Region region)
    {
        if (_cleanupStarted) return;
        if (region.Locked)
        {
            _tray?.ShowNotice("区域已锁定", "请先在区域设置中取消锁定。", WinForms.ToolTipIcon.Warning);
            return;
        }
        var screen = ScreenForRegion(region);
        GetOverlay(screen).BeginMoveResize(region);
    }

    private EditOverlayWindow GetOverlay(WinForms.Screen screen)
    {
        if (_overlays.TryGetValue(screen.DeviceName, out var overlay)) return overlay;
        overlay = new EditOverlayWindow(screen, Regions, DesktopGrid, _editState);
        overlay.OperationCompleted += (_, _) => RefreshRegionLayers();
        _overlays[screen.DeviceName] = overlay;
        return overlay;
    }

    private async Task OpenSettingsAsync()
    {
        var window = new SettingsWindow(Settings);
        if (window.ShowDialog() != true) return;
        RegisterCreateHotkey();
        RefreshRegionLayers();
        await Task.CompletedTask;
    }

    private async Task OpenRegionEditorAsync(Region region)
    {
        var current = Regions.FindRegion(region.Id);
        if (current is null) return;
        var edited = current.Clone();
        var editor = new RegionEditorWindow(edited);
        if (editor.ShowDialog() != true) return;

        if (editor.DeleteRequested)
        {
            await DeleteRegionWithPromptAsync(current);
            return;
        }

        try
        {
            await Regions.UpdateRegionAsync(edited);
            RefreshRegionLayers();
            if (editor.EnterDesktopEditMode && !edited.Locked) BeginMoveResize(edited);
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "区域保存失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task DeleteRegionWithPromptAsync(Region region)
    {
        var items = Regions.GetItems(region.Id);
        var dialog = new DeleteRegionWindow(items.Count);
        if (dialog.ShowDialog() != true) return;

        try
        {
            if (dialog.SelectedMode == RegionDeleteMode.RecycleRealContent)
            {
                var real = items
                    .Where(item => item.SourceType is not (ItemSourceType.ThisPc or ItemSourceType.RecycleBin or ItemSourceType.UserFolder or ItemSourceType.Network))
                    .Select(item => item.SourcePath)
                    .Where(path => File.Exists(path) || Directory.Exists(path))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                var fileCount = real.Count(File.Exists);
                var folderCount = real.Count(Directory.Exists);
                if (MessageBox.Show(
                        $"将 {fileCount} 个文件和 {folderCount} 个文件夹移入 Windows 回收站？\n此操作不会永久删除。",
                        "二次确认",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    return;
                await _fileOperations.MoveToRecycleBinAsync(real);
            }
            else if (dialog.SelectedMode == RegionDeleteMode.ReturnToDesktop)
            {
                await MoveItemsToDesktopWithRollbackAsync(items);
            }

            await Regions.DeleteRegionAsync(region.Id);
            RefreshRegionLayers();
        }
        catch (Exception exception)
        {
            MessageBox.Show($"删除流程未完成，区域数据已保留。\n{exception.Message}", "删除失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task MoveItemsToDesktopWithRollbackAsync(IReadOnlyList<RegionItem> items)
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var candidates = items
            .Where(item => item.SourceType is not (ItemSourceType.ThisPc or ItemSourceType.RecycleBin or ItemSourceType.UserFolder or ItemSourceType.Network))
            .Select(item => item.SourcePath)
            .Where(path => File.Exists(path) || Directory.Exists(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(path => !string.Equals(Path.GetDirectoryName(path), desktop, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        foreach (var path in candidates)
        {
            var target = Path.Combine(desktop, Path.GetFileName(path));
            if (File.Exists(target) || Directory.Exists(target)) throw new IOException($"桌面已存在同名项目：{Path.GetFileName(path)}");
            if (Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("为保护应用本体，不允许把 .exe 移到桌面；请先移除该入口。");
        }

        var moved = new List<(string Source, string Target)>();
        try
        {
            foreach (var source in candidates)
            {
                var target = Path.Combine(desktop, Path.GetFileName(source));
                await _fileOperations.MoveFileAsync(source, desktop);
                moved.Add((source, target));
            }
        }
        catch
        {
            foreach (var pair in moved.AsEnumerable().Reverse())
            {
                try
                {
                    if (Directory.Exists(pair.Target)) Directory.Move(pair.Target, pair.Source);
                    else if (File.Exists(pair.Target)) File.Move(pair.Target, pair.Source);
                }
                catch
                {
                    // Continue rollback attempts for the remaining paths.
                }
            }
            throw;
        }
    }

    private void RegisterCreateHotkey()
    {
        if (_messageSource is null) return;
        NativeMethods.UnregisterHotKey(_messageSource.Handle, CreateRegionHotkeyId);
        if (!HotkeyParser.TryParse(Settings.Settings.CreateRegionHotkey, out var modifiers, out var key))
        {
            _tray?.ShowNotice("快捷键未注册", "创建区域快捷键格式无效。", WinForms.ToolTipIcon.Warning);
            return;
        }
        if (!NativeMethods.RegisterHotKey(_messageSource.Handle, CreateRegionHotkeyId, modifiers, key))
            _tray?.ShowNotice("快捷键未注册", $"{Settings.Settings.CreateRegionHotkey} 已被其他程序占用。", WinForms.ToolTipIcon.Warning);
    }

    private IntPtr MessageWindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == CreateRegionHotkeyId)
        {
            handled = true;
            BeginCreateMode();
        }
        else if (_taskbarCreatedMessage != 0 && msg == _taskbarCreatedMessage)
        {
            _ = ReattachAfterTaskbarCreatedAsync();
        }
        else if (msg is NativeMethods.WM_SETTINGCHANGE or NativeMethods.WM_DPICHANGED)
        {
            DesktopGrid.Invalidate();
            RefreshRegionLayers();
        }
        else if (msg == NativeMethods.WM_DISPLAYCHANGE)
        {
            DesktopGrid.Invalidate();
        }
        return IntPtr.Zero;
    }

    private async Task ReattachAfterTaskbarCreatedAsync()
    {
        await Task.Delay(1200);
        if (_cleanupStarted) return;
        foreach (var layer in _layers.Values.ToArray())
        {
            try { layer.Reattach(); }
            catch (Exception exception) { HandleLayerAttachmentFailure(layer.Screen.DeviceName, exception); }
        }
        DesktopGrid.Invalidate();
        RefreshRegionLayers();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_cleanupStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_cleanupStarted) return;
            _displaySettingsDebounceTimer.Stop();
            _displaySettingsDebounceTimer.Start();
        });
    }

    private void OnDisplaySettingsDebounceTick(object? sender, EventArgs e)
    {
        _displaySettingsDebounceTimer.Stop();
        if (_cleanupStarted) return;
        RebuildRegionLayers();
    }

    private void OnActivationEvent(object? state, bool timedOut)
    {
        if (timedOut || _cleanupStarted) return;
        Dispatcher.BeginInvoke(ShowRunningNotice);
    }

    private void OnShutdownEvent(object? state, bool timedOut)
    {
        if (timedOut || _cleanupStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_cleanupStarted) return;
            _ = RequestExitAsync();
        });
    }

    private static void SignalShutdownRequest()
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(ShutdownEventName, out var shutdownEvent)) return;
            using (shutdownEvent)
            {
                shutdownEvent.Set();
            }
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            // No main-instance shutdown event is available.
        }
        catch (UnauthorizedAccessException)
        {
            // The helper must still exit without UI if the event cannot be opened.
        }
    }

    private void ShowRunningNotice()
    {
        if (_cleanupStarted) return;
        const string message = "DeskRegions 正在运行，右键托盘图标操作";
        _tray?.ShowRunningNotice();
        var primary = _layers.Values.FirstOrDefault(layer => layer.Screen.Primary) ?? _layers.Values.FirstOrDefault();
        primary?.ShowStartupHint(message, TimeSpan.FromSeconds(2));
    }

    private void HandleLayerAttachmentFailure(string monitorId, Exception exception)
    {
        if (_cleanupStarted) return;

        if (_layers.Remove(monitorId, out var failedLayer))
        {
            try { failedLayer.CloseLayer(); }
            catch { /* A failed Layer A is discarded and never retried. */ }
        }

        var zOrderFailure = FindZOrderFailure(exception);
        var signature = zOrderFailure?.Signature ?? "-1|-1|none|0x0|0x0|0x0";
        var measurementText = zOrderFailure?.MeasurementText ?? "ourIndex=-1, defViewIndex=-1, wallpaperIndex=none";
        var isNewSignature = RecordLayerAttachmentFailure(
            signature,
            $"Layer A 挂载失败 ({monitorId})",
            exception);
        if (!isNewSignature) return;

        try
        {
            _tray?.ShowNotice(
                "区域层挂载失败",
                $"{measurementText}；详见日志。",
                WinForms.ToolTipIcon.Error);
        }
        catch
        {
            // A tray notification failure must not promote a layer failure to the fatal startup path.
        }
    }

    private bool RecordLayerAttachmentFailure(string signature, string title, Exception exception)
    {
        lock (_layerFailureLogGate)
        {
            if (string.Equals(_layerFailureSignature, signature, StringComparison.Ordinal))
            {
                _layerFailureRepeatCount++;
                return false;
            }

            FlushLayerAttachmentFailureSummaryNoLock();
            _layerFailureSignature = signature;
            _layerFailureRepeatCount = 0;
            _layerFailureLogPath = WriteCrashLog(title, exception);
            return true;
        }
    }

    private void FlushLayerAttachmentFailureSummary()
    {
        lock (_layerFailureLogGate)
        {
            FlushLayerAttachmentFailureSummaryNoLock();
            _layerFailureSignature = null;
            _layerFailureLogPath = null;
        }
    }

    private void FlushLayerAttachmentFailureSummaryNoLock()
    {
        if (_layerFailureRepeatCount <= 0 || string.IsNullOrWhiteSpace(_layerFailureLogPath)) return;
        try
        {
            File.AppendAllText(
                _layerFailureLogPath,
                $"{Environment.NewLine}{DateTimeOffset.Now:O} 重复失败汇总: " +
                $"signature={_layerFailureSignature}, suppressedCount={_layerFailureRepeatCount}{Environment.NewLine}");
        }
        catch
        {
            // A summary append failure must not start another logging loop.
        }
        finally
        {
            _layerFailureRepeatCount = 0;
        }
    }

    private void WriteRebuildSummary()
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            File.AppendAllText(
                Path.Combine(LogDirectory, "rebuild-summary.log"),
                $"REBUILD_SUMMARY rebuilt={_rebuildCount} skipped={_rebuildSkippedCount} " +
                $"lastSnapshot={_lastMonitorSnapshot ?? "<none>"}{Environment.NewLine}");
        }
        catch
        {
            // Exit must continue even if the summary cannot be written.
        }
    }
    private static DesktopZOrderException? FindZOrderFailure(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is DesktopZOrderException zOrderFailure) return zOrderFailure;
        }
        return null;
    }

    private async Task RequestExitAsync()
    {
        await CleanupAsync();
        Shutdown(0);
    }

    private async Task CleanupAsync()
    {
        if (_cleanupStarted) return;
        _cleanupStarted = true;
        _displaySettingsDebounceTimer.Stop();
        FlushLayerAttachmentFailureSummary();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _editState.End();

        if (_messageSource is not null)
            NativeMethods.UnregisterHotKey(_messageSource.Handle, CreateRegionHotkeyId);
        foreach (var overlay in _overlays.Values) overlay.CloseOverlay();
        _overlays.Clear();
        foreach (var layer in _layers.Values) layer.CloseLayer();
        _layers.Clear();

        _tray?.Dispose();
        _tray = null;
        if (_messageSource is not null)
        {
            _messageSource.RemoveHook(MessageWindowProc);
            _messageSource.Dispose();
            _messageSource = null;
        }
        _activationRegistration?.Unregister(null);
        _activationRegistration = null;
        _shutdownRegistration?.Unregister(null);
        _shutdownRegistration = null;
        await _recovery.RestoreNativeDesktopAsync();
        _recovery.Dispose();
    }

    private WinForms.Screen ScreenAtCursor()
    {
        if (NativeMethods.GetCursorPos(out var point))
            return WinForms.Screen.FromPoint(new System.Drawing.Point(point.X, point.Y));
        return WinForms.Screen.PrimaryScreen ?? WinForms.Screen.AllScreens[0];
    }

    private static WinForms.Screen ScreenForRegion(Region region)
    {
        if (string.Equals(region.MonitorId, "PRIMARY", StringComparison.OrdinalIgnoreCase))
            return WinForms.Screen.PrimaryScreen ?? WinForms.Screen.AllScreens[0];
        return WinForms.Screen.AllScreens.FirstOrDefault(screen => string.Equals(screen.DeviceName, region.MonitorId, StringComparison.OrdinalIgnoreCase))
            ?? WinForms.Screen.PrimaryScreen
            ?? WinForms.Screen.AllScreens[0];
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        _ = HandleFatalExceptionAsync("界面运行时发生未处理异常", e.Exception);
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception) WriteCrashLog("进程发生未处理异常", exception);
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        WriteCrashLog("后台任务发生未观察异常", e.Exception);
        e.SetObserved();
    }

    private async Task HandleFatalExceptionAsync(string title, Exception exception)
    {
        var logPath = WriteCrashLog(title, exception);
        MessageBox.Show(
            $"{title}，DeskRegions 已停止运行。\n\n错误：{exception.Message}\n\n诊断日志：\n{logPath}",
            "DeskRegions",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        await CleanupAsync();
        Shutdown(-1);
    }

    internal static string WriteCrashLog(string title, Exception exception)
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            var path = Path.Combine(LogDirectory, $"crash-{DateTime.Now:yyyyMMdd-HHmmss-fff}.log");
            File.WriteAllText(path, $"{DateTimeOffset.Now:O}\n{title}\n{exception}");
            return path;
        }
        catch
        {
            return "日志写入失败";
        }
    }
}

