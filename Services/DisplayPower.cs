using System;
using System.Runtime.InteropServices;

namespace Sahran.Services;

internal static class DisplayPower
{
    private const int WM_SYSCOMMAND = 0x0112;
    private const int SC_MONITORPOWER = 0xF170;
    private const int MonitorOff = 2;

    /// <summary>
    /// Switches the display off once. The command goes to one window only (the desktop shell):
    /// broadcasting it to every window makes each of them act on it, so the display could be
    /// switched more than once. Any key press or mouse movement brings the screen back.
    /// </summary>
    public static void TurnOff()
    {
        var target = FindWindow("Progman", null);
        if (target == IntPtr.Zero) target = GetDesktopWindow();
        PostMessage(target, WM_SYSCOMMAND, new IntPtr(SC_MONITORPOWER), new IntPtr(MonitorOff));
    }

    /// <summary>
    /// True on Modern Standby (S0 low power idle) PCs. There the display turning off is itself the
    /// sleep transition, so a real display-off can't be separated from sleeping.
    /// </summary>
    public static bool IsModernStandby { get; } = !IsPwrSuspendAllowed();

    [DllImport("powrprof.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool IsPwrSuspendAllowed();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? windowName);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
