using System;
using System.Drawing;
using System.Windows;
using Forms = System.Windows.Forms;

namespace Sahran.Services;

/// <summary>Notification-area icon: lit moon while awake, grey moon while idle. Right-click opens <see cref="TrayMenu"/>.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon = new();
    private readonly TrayMenu _menu = new();
    private readonly Icon _awake = LoadIcon("sahran.ico");
    private readonly Icon _idle = LoadIcon("sahran-off.ico");

    public event Action? OpenRequested;
    public event Action? ToggleRequested;
    public event Action? ScreenOffRequested;
    public event Action? ExitRequested;

    /// <summary>Asked for each time the menu opens, so it never shows stale numbers.</summary>
    public Func<TrayStatus>? StatusProvider { get; set; }

    public TrayIcon()
    {
        _menu.OpenRequested += () => OpenRequested?.Invoke();
        _menu.ToggleRequested += () => ToggleRequested?.Invoke();
        _menu.ScreenOffRequested += () => ScreenOffRequested?.Invoke();
        _menu.ExitRequested += () => ExitRequested?.Invoke();

        _icon.Icon = _idle;
        _icon.Text = "سهران";
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
                OpenRequested?.Invoke();
            else if (e.Button == Forms.MouseButtons.Right && StatusProvider is { } provider)
                _menu.ShowAt(Forms.Cursor.Position, provider());
        };
        _icon.Visible = true;
    }

    public void SetState(bool awake, string tooltip)
    {
        _icon.Icon = awake ? _awake : _idle;
        _icon.Text = tooltip.Length > 127 ? tooltip[..127] : tooltip;
    }

    public void Notify(string title, string text) =>
        _icon.ShowBalloonTip(4000, title, text, Forms.ToolTipIcon.None);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Close();
        _awake.Dispose();
        _idle.Dispose();
    }

    private static Icon LoadIcon(string name)
    {
        var info = Application.GetResourceStream(new Uri($"pack://application:,,,/Assets/{name}"))!;
        using var stream = info.Stream;
        return new Icon(stream, Forms.SystemInformation.SmallIconSize);
    }
}
