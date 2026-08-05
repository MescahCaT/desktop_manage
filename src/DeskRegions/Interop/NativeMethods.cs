using System;
using System.Runtime.InteropServices;
using System.Text;

namespace DeskRegions.Interop;

internal static class NativeMethods
{
    public const int SW_SHOW = 5;
    public const int SW_SHOWNOACTIVATE = 4;
    public const int WM_HOTKEY = 0x0312;
    public const int WM_SETTINGCHANGE = 0x001A;
    public const int WM_DISPLAYCHANGE = 0x007E;
    public const int WM_DPICHANGED = 0x02E0;
    public const int GWL_STYLE = -16;
    public const int GWL_EXSTYLE = -20;
    public const int WS_CHILD = 0x40000000;
    public const int WS_POPUP = unchecked((int)0x80000000);
    public const int WS_EX_TRANSPARENT = 0x20;
    public const int WS_EX_TOOLWINDOW = 0x80;
    public const int WS_EX_NOACTIVATE = 0x08000000;
    public const int WS_EX_LAYERED = 0x80000;
    public const int WS_EX_APPWINDOW = 0x40000;
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_SHOWWINDOW = 0x0040;
    public const uint SWP_FRAMECHANGED = 0x0020;
    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_WIN = 0x0008;
    public const uint LVM_FIRST = 0x1000;
    public const uint LVM_GETITEMSPACING = LVM_FIRST + 51;
    public const uint GW_HWNDNEXT = 2;
    public const uint GW_CHILD = 5;
    public static readonly IntPtr HWND_BOTTOM = new(1);
    public static readonly IntPtr HWND_TOPMOST = new(-1);

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    public delegate bool EnumChildProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)] public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool EnumChildWindows(IntPtr hWndParent, EnumChildProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parentHandle, IntPtr childAfter, string? lpszClass, string? lpszWindow);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)] public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)] public static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string lpString);
    [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr hWnd, ref POINT point);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr hWnd, ref POINT point);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT point);
    [DllImport("kernel32.dll")] public static extern void SetLastError(uint dwErrCode);

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }

    public static InvalidOperationException Win32Failure(string operation) =>
        new($"{operation} failed with Win32 error {Marshal.GetLastWin32Error()}.");

    public static IntPtr FindDesktopListView()
    {
        var progman = FindWindow("Progman", null);
        IntPtr list = IntPtr.Zero;
        EnumWindows((top, _) =>
        {
            var defView = FindShellDefView(top);
            if (defView != IntPtr.Zero) list = FindListView(defView);
            return list == IntPtr.Zero;
        }, IntPtr.Zero);

        if (list == IntPtr.Zero && progman != IntPtr.Zero)
        {
            var defView = FindShellDefView(progman);
            if (defView != IntPtr.Zero) list = FindListView(defView);
        }
        return list;
    }

    public static IntPtr FindDesktopHost()
    {
        var list = FindDesktopListView();
        if (list == IntPtr.Zero) return IntPtr.Zero;
        var defView = GetParent(list);
        return defView == IntPtr.Zero ? IntPtr.Zero : GetParent(defView);
    }

    public static IntPtr FindWallpaperWorkerW(IntPtr desktopHost, IntPtr defView)
    {
        if (desktopHost == IntPtr.Zero || !GetClientRect(desktopHost, out var hostRect)) return IntPtr.Zero;
        var hostWidth = Math.Max(0L, (long)hostRect.Right - hostRect.Left);
        var hostHeight = Math.Max(0L, (long)hostRect.Bottom - hostRect.Top);
        if (hostWidth == 0 || hostHeight == 0) return IntPtr.Zero;

        IntPtr wallpaperWorker = IntPtr.Zero;
        EnumChildWindows(desktopHost, (child, _) =>
        {
            if (GetParent(child) != desktopHost) return true;
            if (child == defView || !IsWindowVisible(child)) return true;
            if (!string.Equals(GetClassNameText(child), "WorkerW", StringComparison.Ordinal)) return true;
            if (!GetWindowRect(child, out var childRect)) return true;

            var childWidth = Math.Max(0L, (long)childRect.Right - childRect.Left);
            var childHeight = Math.Max(0L, (long)childRect.Bottom - childRect.Top);
            if (childWidth == 0 || childHeight == 0) return true;
            if (childWidth * 10 < hostWidth * 9 || childHeight * 10 < hostHeight * 9) return true;

            wallpaperWorker = child;
            return false;
        }, IntPtr.Zero);

        return wallpaperWorker;
    }
    private static IntPtr FindShellDefView(IntPtr top)
    {
        var defView = FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView != IntPtr.Zero) return defView;
        EnumChildWindows(top, (child, _) =>
        {
            var nested = FindWindowEx(child, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (nested == IntPtr.Zero) return true;
            defView = nested;
            return false;
        }, IntPtr.Zero);
        return defView;
    }

    private static IntPtr FindListView(IntPtr defView)
    {
        var list = FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
        if (list != IntPtr.Zero) return list;
        EnumChildWindows(defView, (child, _) =>
        {
            if (GetClassNameText(child) != "SysListView32") return true;
            list = child;
            return false;
        }, IntPtr.Zero);
        return list;
    }

    public static string GetClassNameText(IntPtr hwnd)
    {
        var buffer = new StringBuilder(256);
        return GetClassName(hwnd, buffer, buffer.Capacity) > 0 ? buffer.ToString() : string.Empty;
    }
}

