using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;using System.Diagnostics;
using DeskRegions.Interop;

namespace DeskRegions.Services;

public sealed class RecoveryAgent : IRecoveryAgent, IDisposable
{
    private readonly string _markerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskRegions", "desktop-owner.lock");
    private Process? _helper;

    public async Task RegisterDesktopOwnershipAsync(CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_markerPath)!);
        await File.WriteAllTextAsync(_markerPath, Environment.ProcessId.ToString(), cancellationToken);
        var helperPath = Path.Combine(AppContext.BaseDirectory, "DeskRegions.Recovery.exe");
        if (!File.Exists(helperPath)) return;
        _helper = Process.Start(new ProcessStartInfo(helperPath, $"--parent {Environment.ProcessId}") { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden });
    }

    public Task RestoreNativeDesktopAsync(CancellationToken cancellationToken = default)
    {
        var list = NativeMethods.FindDesktopListView();
        if (list != IntPtr.Zero) NativeMethods.ShowWindow(list, NativeMethods.SW_SHOW);
        try { if (File.Exists(_markerPath)) File.Delete(_markerPath); } catch { }
        return Task.CompletedTask;
    }

    public Task RestoreAfterExplorerRestartAsync(CancellationToken cancellationToken = default) => RestoreNativeDesktopAsync(cancellationToken);
    public bool DetectMainProcessFailure() => !File.Exists(_markerPath) || !int.TryParse(File.ReadAllText(_markerPath), out var pid) || pid != Environment.ProcessId;
    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public void Dispose() => _helper?.Dispose();
}




