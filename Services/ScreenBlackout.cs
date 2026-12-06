using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Sahran.Native;
using Forms = System.Windows.Forms;

namespace Sahran.Services;

/// <summary>
/// Darkens every screen without turning the display off, so Windows never enters Modern Standby:
/// a black window over each monitor, and brightness at 0 to save power. The first key press or
/// mouse movement ends it, and the original brightness comes back.
/// </summary>
internal sealed class ScreenBlackout
{
    private readonly List<Window> _covers = new();
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly PowerPlanOverride _brightness = PowerPlanOverride.ForBlackout();
    private uint _baseline;

    public bool IsActive => _covers.Count > 0;

    /// <summary>Raised once, when user input ended the blackout.</summary>
    public event Action? Ended;

    public ScreenBlackout()
    {
        _watch.Tick += (_, _) => CheckInput();
    }

    /// <summary>Covers the screens. A failure to dim only means the backlight stays as it was.</summary>
    public void Start(out string? brightnessError)
    {
        brightnessError = null;
        if (IsActive) return;

        if (!_brightness.TryApply(out var error))
            brightnessError = error;

        foreach (var screen in Forms.Screen.AllScreens)
            _covers.Add(CreateCover(screen.Bounds));

        // Taken after the covers exist, so the click that started this isn't mistaken for waking up.
        _baseline = LastInputTick();
        _watch.Start();
    }

    public void Stop()
    {
        _watch.Stop();
        foreach (var cover in _covers)
            cover.Close();
        _covers.Clear();
        _brightness.Restore();
    }

    private void CheckInput()
    {
        if (LastInputTick() == _baseline) return;
        Stop();
        Ended?.Invoke();
    }

    private static Window CreateCover(System.Drawing.Rectangle bounds)
    {
        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Background = Brushes.Black,
            Cursor = Cursors.None,
            Title = "سهران",
            Left = bounds.X,
            Top = bounds.Y,
            Width = 1,
            Height = 1,
        };
        window.Show();

        // Pixel placement through Win32, so it's right on every monitor whatever its scaling.
        var handle = new WindowInteropHelper(window).Handle;
        NativeMethods.SetWindowPos(handle, NativeMethods.HWND_TOPMOST, bounds.X, bounds.Y, bounds.Width, bounds.Height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
        return window;
    }

    private static uint LastInputTick()
    {
        var info = new NativeMethods.LastInputInfo { Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.LastInputInfo>() };
        return NativeMethods.GetLastInputInfo(ref info) ? info.Time : 0;
    }
}
