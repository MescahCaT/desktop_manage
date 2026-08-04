using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DeskRegions.Recovery;

internal static class Program
{
    public static int Main(string[] args)
    {
        if (Array.Exists(args, arg => string.Equals(arg, "--restore-now", StringComparison.OrdinalIgnoreCase)))
        {
            return NativeDesktop.ShowIcons() ? 0 : 2;
        }

        var index = Array.IndexOf(args, "--parent");
        if (index < 0 || index + 1 >= args.Length || !int.TryParse(args[index + 1], out var parentPid)) return 2;
        try { using var parent = Process.GetProcessById(parentPid); parent.WaitForExit(); } catch { }
        return NativeDesktop.ShowIcons() ? 0 : 2;
    }
}

internal static class NativeDesktop
{
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? className, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string? className, string? title);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int command);

    public static bool ShowIcons()
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var list = FindDesktopListView();
            if (list != IntPtr.Zero)
            {
                ShowWindow(list, 5);
                return true;
            }
            Thread.Sleep(500);
        }
        return false;
    }

    private static IntPtr FindDesktopListView()
    {
        // The Progman title is localized, so only match its class name.
        var progman = FindWindow("Progman", null);
        IntPtr list = IntPtr.Zero;
        EnumWindows((top, _) =>
        {
            var defView = FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView == IntPtr.Zero)
            {
                EnumChildWindows(top, (child, _) =>
                {
                    var nested = FindWindowEx(child, IntPtr.Zero, "SHELLDLL_DefView", null);
                    if (nested != IntPtr.Zero)
                    {
                        defView = nested;
                        return false;
                    }
                    return true;
                }, IntPtr.Zero);
            }

            if (defView != IntPtr.Zero) list = FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
            return list == IntPtr.Zero;
        }, IntPtr.Zero);

        if (list == IntPtr.Zero && progman != IntPtr.Zero)
        {
            var defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero) list = FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
        }
        return list;
    }
}
