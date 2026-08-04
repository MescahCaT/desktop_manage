using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using DeskRegions.Interop;
using DeskRegions.Services;

namespace DeskRegions;

public partial class App : Application
{
    private static readonly string LogDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DeskRegions",
        "logs");

    public static DatabaseService Database { get; } = new();
    public static RegionService Regions { get; } = new(Database);
    public static AppSettingsService Settings { get; } = new(Database);

    private Mutex? _instanceMutex;
    private bool _ownsInstanceMutex;

    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (Array.Exists(e.Args, argument => string.Equals(argument, "--runtime-check", StringComparison.OrdinalIgnoreCase)))
        {
            Shutdown(0);
            return;
        }

        _instanceMutex = new Mutex(true, "Local\\DeskRegions.SingleInstance", out _ownsInstanceMutex);
        if (!_ownsInstanceMutex)
        {
            MessageBox.Show("DeskRegions 已经在运行。请到任务栏右下角的托盘区域查找 DeskRegions 图标。", "DeskRegions", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        try
        {
            await Regions.InitializeAsync();
            await Settings.InitializeAsync();

            if (!Settings.Settings.DesktopCaptureAcknowledged)
            {
                // 旧版本曾默认开启接管。升级后先强制关闭，只有用户明确确认才允许重新开启。
                Settings.Settings.DesktopCaptureEnabled = false;
                await Settings.SaveAsync();
            }

            var safeMode = Array.Exists(e.Args, argument => string.Equals(argument, "--safe-mode", StringComparison.OrdinalIgnoreCase));
            if (safeMode)
            {
                // 安全模式只在本次进程中暂停桌面接管，不修改用户保存的设置。
                Settings.Settings.DesktopCaptureEnabled = false;
            }

            var window = new MainWindow(Regions, Settings, new FileOperationService(Database));
            MainWindow = window;
            window.Show();
        }
        catch (Exception exception)
        {
            HandleFatalException("应用启动失败", exception);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_ownsInstanceMutex) _instanceMutex?.ReleaseMutex();
        _instanceMutex?.Dispose();
        _instanceMutex = null;
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        HandleFatalException("界面运行时发生未处理异常", e.Exception);
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
        {
            WriteCrashLog("进程发生未处理异常", exception);
        }
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        WriteCrashLog("后台任务发生未观察异常", e.Exception);
        e.SetObserved();
    }

    private void HandleFatalException(string title, Exception exception)
    {
        RestoreNativeDesktopBestEffort();
        var logPath = WriteCrashLog(title, exception);

        MessageBox.Show(
            $"{title}，DeskRegions 已停止运行。\n\n错误：{exception.Message}\n\n诊断日志：\n{logPath}",
            "DeskRegions",
            MessageBoxButton.OK,
            MessageBoxImage.Error);

        Shutdown(-1);
    }

    private static string WriteCrashLog(string title, Exception exception)
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            var path = Path.Combine(LogDirectory, $"crash-{DateTime.Now:yyyyMMdd-HHmmss-fff}.log");
            File.WriteAllText(path,
                $"{title}{Environment.NewLine}" +
                $"Time: {DateTimeOffset.Now:O}{Environment.NewLine}" +
                $"Process: {Environment.ProcessPath}{Environment.NewLine}" +
                $"OS: {Environment.OSVersion}{Environment.NewLine}" +
                $"Runtime: {Environment.Version}{Environment.NewLine}{Environment.NewLine}" +
                exception);
            return path;
        }
        catch
        {
            return "无法写入诊断日志";
        }
    }

    private static void RestoreNativeDesktopBestEffort()
    {
        try
        {
            var desktopListView = NativeMethods.FindDesktopListView();
            if (desktopListView != IntPtr.Zero)
            {
                NativeMethods.ShowWindow(desktopListView, NativeMethods.SW_SHOW);
            }
        }
        catch
        {
            // 恢复动作不能掩盖原始异常。
        }
    }
}







