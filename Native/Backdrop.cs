using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Sahran.Native;

internal static class Backdrop
{
    /// <summary>
    /// Puts the Windows 11 acrylic material behind the window. Returns false on systems that
    /// don't support it (before 22H2), so the caller can paint an opaque background instead.
    /// </summary>
    public static bool TryApplyAcrylic(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return false;

        int dark = 1;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        int round = NativeMethods.DWMWCP_ROUND;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));

        // With the frame extended over the whole window, DWM would draw its own caption
        // buttons behind ours. Dropping the system menu style hides them.
        int style = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_STYLE);
        NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_STYLE, style & ~NativeMethods.WS_SYSMENU);

        if (Environment.OSVersion.Version.Build < 22621) return false;

        if (HwndSource.FromHwnd(hwnd) is { CompositionTarget: { } target })
            target.BackgroundColor = Colors.Transparent;

        var margins = new NativeMethods.Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        NativeMethods.DwmExtendFrameIntoClientArea(hwnd, ref margins);

        int backdrop = NativeMethods.DWMSBT_TRANSIENTWINDOW;
        return NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int)) == 0;
    }
}
