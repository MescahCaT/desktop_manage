using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using DeskRegions.Interop;
using WinForms = System.Windows.Forms;

namespace DeskRegions.Desktop;

public sealed class DesktopHostAttachment : IDisposable
{
    private readonly Window _window;
    private WinForms.Screen _screen;
    private IntPtr _handle;
    private IntPtr _desktopHost;
    private IntPtr _defView;
    private IntPtr _wallpaperWorker;
    private IntPtr _insertAfter;
    private IntPtr _originalParent;
    private IntPtr _originalStyle;
    private IntPtr _originalExStyle;
    private bool _captured;
    private bool _attached;

    public DesktopHostAttachment(Window window, WinForms.Screen screen)
    {
        _window = window;
        _screen = screen;
    }

    public bool IsAttached => _attached;

    public void Attach()
    {
        _handle = new WindowInteropHelper(_window).EnsureHandle();
        if (_attached)
        {
            ReassertZOrder();
            return;
        }

        if (_window.IsVisible) _window.Hide();
        _desktopHost = NativeMethods.FindDesktopHost();
        if (_desktopHost == IntPtr.Zero) throw new InvalidOperationException("Windows desktop host window (WorkerW/Progman) was not found.");

        if (!_captured)
        {
            _originalParent = NativeMethods.GetParent(_handle);
            _originalStyle = NativeMethods.GetWindowLongPtr(_handle, NativeMethods.GWL_STYLE);
            _originalExStyle = NativeMethods.GetWindowLongPtr(_handle, NativeMethods.GWL_EXSTYLE);
            _captured = true;
        }

        var childStyle = (_originalStyle.ToInt64() & ~NativeMethods.WS_POPUP) | NativeMethods.WS_CHILD;
        SetWindowLongChecked(NativeMethods.GWL_STYLE, new IntPtr(childStyle), "SetWindowLongPtr(GWL_STYLE)");
        var exStyle = (_originalExStyle.ToInt64() | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TRANSPARENT) & ~NativeMethods.WS_EX_APPWINDOW;
        SetWindowLongChecked(NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle), "SetWindowLongPtr(GWL_EXSTYLE)");

        NativeMethods.SetLastError(0);
        var previousParent = NativeMethods.SetParent(_handle, _desktopHost);
        if (previousParent == IntPtr.Zero && Marshal.GetLastWin32Error() != 0) throw NativeMethods.Win32Failure("SetParent");
        if (NativeMethods.GetParent(_handle) != _desktopHost) throw new InvalidOperationException("DeskRegions region layer could not attach to the desktop host.");

        ResolveZOrderAnchors();
        ApplyBounds();
        _attached = true;
        _window.Show();
    }

    public void ReassertZOrder()
    {
        _handle = new WindowInteropHelper(_window).EnsureHandle();
        var currentDesktopHost = NativeMethods.FindDesktopHost();
        if (!_attached || currentDesktopHost == IntPtr.Zero || NativeMethods.GetParent(_handle) != currentDesktopHost)
        {
            _attached = false;
            Attach();
            return;
        }

        _desktopHost = currentDesktopHost;
        ResolveZOrderAnchors();
        ApplyBounds();
    }

    public void UpdateScreen(WinForms.Screen screen)
    {
        _screen = screen;
        if (_attached) ReassertZOrder();
    }

    public void ApplyBounds()
    {
        if (_handle == IntPtr.Zero || _desktopHost == IntPtr.Zero) return;
        var origin = new NativeMethods.POINT(_screen.Bounds.Left, _screen.Bounds.Top);
        if (!NativeMethods.ScreenToClient(_desktopHost, ref origin)) throw NativeMethods.Win32Failure("ScreenToClient(desktop host)");
        if (!NativeMethods.SetWindowPos(
            _handle,
            _insertAfter,
            origin.X,
            origin.Y,
            _screen.Bounds.Width,
            _screen.Bounds.Height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED))
            throw NativeMethods.Win32Failure("SetWindowPos(region layer)");

        ValidateZOrder();
    }

    public void Detach()
    {
        if (!_captured || _handle == IntPtr.Zero || !NativeMethods.IsWindow(_handle)) return;
        if (_window.IsVisible) _window.Hide();
        NativeMethods.SetParent(_handle, _originalParent);
        NativeMethods.SetWindowLongPtr(_handle, NativeMethods.GWL_STYLE, _originalStyle);
        NativeMethods.SetWindowLongPtr(_handle, NativeMethods.GWL_EXSTYLE, _originalExStyle);
        NativeMethods.SetWindowPos(_handle, NativeMethods.HWND_BOTTOM, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);
        _defView = IntPtr.Zero;
        _wallpaperWorker = IntPtr.Zero;
        _insertAfter = IntPtr.Zero;
        _attached = false;
    }

    public void Dispose() => Detach();

    private void ResolveZOrderAnchors()
    {
        _defView = NativeMethods.FindWindowEx(_desktopHost, IntPtr.Zero, "SHELLDLL_DefView", null);
        _wallpaperWorker = NativeMethods.FindWallpaperWorkerW(_desktopHost, _defView);
        _insertAfter = DesktopZOrderPolicy.SelectInsertAfter(_defView);
    }

    private void ValidateZOrder()
    {
        var ourIndex = FindDirectChildIndex(_handle);
        var defViewIndex = FindDirectChildIndex(_defView);
        int? wallpaperIndex = _wallpaperWorker == IntPtr.Zero ? null : FindDirectChildIndex(_wallpaperWorker);
        if (DesktopZOrderPolicy.IsValid(ourIndex, defViewIndex, wallpaperIndex)) return;

        var childWindowDump = DumpDirectChildWindows();
        throw new DesktopZOrderException(
            ourIndex,
            defViewIndex,
            wallpaperIndex,
            _handle,
            _defView,
            _wallpaperWorker,
            childWindowDump);
    }

    private string DumpDirectChildWindows()
    {
        var dump = new StringBuilder();
        var index = 0;
        for (var child = NativeMethods.GetWindow(_desktopHost, NativeMethods.GW_CHILD);
             child != IntPtr.Zero;
             child = NativeMethods.GetWindow(child, NativeMethods.GW_HWNDNEXT), index++)
        {
            if (NativeMethods.GetParent(child) != _desktopHost) continue;
            var className = NativeMethods.GetClassNameText(child);
            var visible = NativeMethods.IsWindowVisible(child);
            var rectText = NativeMethods.GetWindowRect(child, out var rect)
                ? $"left={rect.Left}, top={rect.Top}, right={rect.Right}, bottom={rect.Bottom}, width={rect.Right - rect.Left}, height={rect.Bottom - rect.Top}"
                : "GetWindowRect failed";
            dump.AppendLine(
                $"index={index}, handle=0x{child.ToInt64():X}, class={className}, visible={visible}, rect=({rectText})");
        }

        if (dump.Length == 0) dump.AppendLine("<no direct child windows>");
        return dump.ToString().TrimEnd();
    }

    private int FindDirectChildIndex(IntPtr target)
    {
        if (target == IntPtr.Zero) return -1;
        var index = 0;
        for (var child = NativeMethods.GetWindow(_desktopHost, NativeMethods.GW_CHILD);
             child != IntPtr.Zero;
             child = NativeMethods.GetWindow(child, NativeMethods.GW_HWNDNEXT), index++)
        {
            if (child == target && NativeMethods.GetParent(child) == _desktopHost) return index;
        }
        return -1;
    }

    private void SetWindowLongChecked(int index, IntPtr value, string operation)
    {
        NativeMethods.SetLastError(0);
        var previous = NativeMethods.SetWindowLongPtr(_handle, index, value);
        if (previous == IntPtr.Zero && Marshal.GetLastWin32Error() != 0) throw NativeMethods.Win32Failure(operation);
    }
}