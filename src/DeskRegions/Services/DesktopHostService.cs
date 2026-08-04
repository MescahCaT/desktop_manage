using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Interop;
using DeskRegions.Interop;
using DeskRegions.Models;

namespace DeskRegions.Services;

public sealed class DesktopHostService : IDesktopHost
{
    private readonly MainWindow _window;
    private IntPtr _desktopListView;
    private IntPtr _desktopHost;
    private IntPtr _originalParent;
    private IntPtr _originalStyle;
    private bool _styleCaptured;
    private bool _attached;
    public bool IsAttached => _attached;

    public DesktopHostService(MainWindow window) => _window = window;

    public Task AttachAsync(CancellationToken cancellationToken = default) => AttachCoreAsync(false, cancellationToken);
    public Task ReattachAfterExplorerRestartAsync(CancellationToken cancellationToken = default) => AttachCoreAsync(true, cancellationToken);

    private async Task AttachCoreAsync(bool force, CancellationToken cancellationToken)
    {
        if (_attached && !force) return;

        await _window.Dispatcher.InvokeAsync(() =>
        {
            _desktopListView = NativeMethods.FindDesktopListView();
            _desktopHost = NativeMethods.FindDesktopHost();
            var handle = new WindowInteropHelper(_window).Handle;

            if (_desktopListView == IntPtr.Zero)
                throw new InvalidOperationException("Windows desktop icon list (SysListView32) was not found.");
            if (_desktopHost == IntPtr.Zero)
                throw new InvalidOperationException("Windows desktop host window (WorkerW/Progman) was not found.");
            if (handle == IntPtr.Zero)
                throw new InvalidOperationException("DeskRegions native window handle was not created.");

            try
            {
                if (!_styleCaptured)
                {
                    _originalParent = NativeMethods.GetParent(handle);
                    _originalStyle = NativeMethods.GetWindowLongPtr(handle, NativeMethods.GWL_STYLE);
                    _styleCaptured = true;
                }

                // SetParent does not automatically convert a top-level WPF window to a child window.
                // Without WS_CHILD, Explorer may reject the reparenting or leave the window detached.
                var childStyle = (_originalStyle.ToInt64() & ~NativeMethods.WS_POPUP) | NativeMethods.WS_CHILD;
                if (NativeMethods.SetWindowLongPtr(handle, NativeMethods.GWL_STYLE, new IntPtr(childStyle)) == IntPtr.Zero && Marshal.GetLastWin32Error() != 0)
                    throw NativeMethods.Win32Failure("SetWindowLongPtr(GWL_STYLE)");

                NativeMethods.SetLastError(0);
                var previousParent = NativeMethods.SetParent(handle, _desktopHost);
                var parentError = Marshal.GetLastWin32Error();
                if (previousParent == IntPtr.Zero && parentError != 0)
                    throw NativeMethods.Win32Failure("SetParent");

                if (NativeMethods.GetParent(handle) != _desktopHost)
                    throw new InvalidOperationException(
                        $"DeskRegions could not attach to the Windows desktop host. target=0x{_desktopHost.ToInt64():X}, actual=0x{NativeMethods.GetParent(handle).ToInt64():X}, lastError={Marshal.GetLastWin32Error()}.");

                NativeMethods.ShowWindow(handle, NativeMethods.SW_SHOWNOACTIVATE);
                if (!NativeMethods.SetWindowPos(handle, NativeMethods.HWND_BOTTOM, 0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE |
                    NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_FRAMECHANGED))
                    throw NativeMethods.Win32Failure("SetWindowPos");

                // Only hide the native icon list after our own host is attached successfully.
                if (!NativeMethods.ShowWindow(_desktopListView, NativeMethods.SW_HIDE))
                    throw NativeMethods.Win32Failure("ShowWindow(SysListView32, SW_HIDE)");

                _attached = true;
            }
            catch
            {
                RestoreWindowParentAndStyle(handle);
                _attached = false;
                if (_desktopListView != IntPtr.Zero && NativeMethods.IsWindow(_desktopListView))
                    NativeMethods.ShowWindow(_desktopListView, NativeMethods.SW_SHOW);
                throw;
            }
        });

        cancellationToken.ThrowIfCancellationRequested();
    }

    public async Task DetachAsync(CancellationToken cancellationToken = default)
    {
        await _window.Dispatcher.InvokeAsync(() =>
        {
            var currentList = NativeMethods.FindDesktopListView();
            if (currentList != IntPtr.Zero) NativeMethods.ShowWindow(currentList, NativeMethods.SW_SHOW);
            else if (_desktopListView != IntPtr.Zero && NativeMethods.IsWindow(_desktopListView)) NativeMethods.ShowWindow(_desktopListView, NativeMethods.SW_SHOW);

            var handle = new WindowInteropHelper(_window).Handle;
            if (handle != IntPtr.Zero) RestoreWindowParentAndStyle(handle);
            _attached = false;
        });
        cancellationToken.ThrowIfCancellationRequested();
    }

    private void RestoreWindowParentAndStyle(IntPtr handle)
    {
        if (!_styleCaptured || handle == IntPtr.Zero || !NativeMethods.IsWindow(handle)) return;

        NativeMethods.SetParent(handle, _originalParent);
        NativeMethods.SetWindowLongPtr(handle, NativeMethods.GWL_STYLE, _originalStyle);
        NativeMethods.SetWindowPos(handle, NativeMethods.HWND_BOTTOM, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);
    }

    public void SetLayerMode(RegionLayerMode mode)
    {
        var handle = new WindowInteropHelper(_window).Handle;
        if (handle == IntPtr.Zero) return;
        var insertAfter = mode == RegionLayerMode.Top ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_BOTTOM;
        NativeMethods.SetWindowPos(handle, insertAfter, 0, 0, 0, 0, NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }

    public void RefreshShellItems() => _window.RefreshDesktopItems();
}
