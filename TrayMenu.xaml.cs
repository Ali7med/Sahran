using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Sahran.Native;
using Sahran.Services;
using Forms = System.Windows.Forms;

namespace Sahran;

/// <summary>What the tray menu says about the app at the moment it opens.</summary>
internal sealed record TrayStatus(bool Active, string Headline, string Detail, string ToggleTitle, string ToggleHint);

/// <summary>
/// The menu behind the tray icon. A small glass window in the same style as the main one,
/// instead of the stock Windows context menu.
/// </summary>
public partial class TrayMenu : Window
{
    private const double Gap = 10;

    private long _hiddenAt;

    internal event Action? OpenRequested;
    internal event Action? ToggleRequested;
    internal event Action? ScreenOffRequested;
    internal event Action? ExitRequested;

    public TrayMenu()
    {
        InitializeComponent();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (!Backdrop.TryApplyAcrylic(this))
            Tint.Background = (Brush)FindResource("NightSolidBrush");
    }

    /// <summary>Opens the menu next to <paramref name="cursor"/> (screen pixels), above the taskbar when it sits at the bottom.</summary>
    internal void ShowAt(System.Drawing.Point cursor, TrayStatus status)
    {
        // Clicking the tray icon while the menu is open first closes it (focus loss), then asks to open it again.
        if (Environment.TickCount64 - _hiddenAt < 250) return;

        Apply(status);

        // No row starts highlighted; the arrow keys begin at the first one.
        Keyboard.ClearFocus();
        FocusManager.SetFocusedElement(this, null);

        Left = Top = -32000;
        Show();
        UpdateLayout();

        var dpi = VisualTreeHelper.GetDpi(this);
        double width = ActualWidth * dpi.DpiScaleX, height = ActualHeight * dpi.DpiScaleY;
        var area = Forms.Screen.FromPoint(cursor).WorkingArea;

        double x = Math.Clamp(cursor.X - width / 2, area.Left + Gap, Math.Max(area.Left + Gap, area.Right - width - Gap));
        double y = cursor.Y - height - Gap;
        if (y < area.Top + Gap) y = cursor.Y + Gap;
        y = Math.Clamp(y, area.Top + Gap, Math.Max(area.Top + Gap, area.Bottom - height - Gap));

        Left = x / dpi.DpiScaleX;
        Top = y / dpi.DpiScaleY;
        Activate();
        Focus();
        PlayEntrance();
    }

    private void Apply(TrayStatus status)
    {
        Headline.Text = status.Headline;
        Headline.Foreground = (Brush)FindResource(status.Active ? "LampBrush" : "InkBrush");
        Detail.Text = status.Detail;
        ToggleTitle.Text = status.ToggleTitle;
        ToggleHint.Text = status.ToggleHint;

        Badge.Fill = (Brush)FindResource(status.Active ? "LampOnFill" : "LampOffFill");
        BadgeMoon.Fill = (Brush)FindResource(status.Active ? "OnLampInkBrush" : "LampBrush");
        BadgeGlow.Opacity = status.Active ? 0.45 : 0;

        // Play on the idle lamp, stop on the lit one.
        ToggleIcon.Data = Geometry.Parse(status.Active
            ? "M12,2.5 A9.5,9.5 0 1 0 12,21.5 A9.5,9.5 0 1 0 12,2.5 M9,9 H15 V15 H9 Z"
            : "M12,2.5 A9.5,9.5 0 1 0 12,21.5 A9.5,9.5 0 1 0 12,2.5 M10,8.5 L16,12 L10,15.5 Z");
    }

    private void PlayEntrance()
    {
        if (!SystemParameters.ClientAreaAnimation) return;

        var duration = TimeSpan.FromMilliseconds(150);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        MenuRoot.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        Slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, duration) { EasingFunction = ease });
    }

    private void HideThenRun(Action? action)
    {
        HideMenu();
        action?.Invoke();
    }

    private void HideMenu()
    {
        if (!IsVisible) return;
        _hiddenAt = Environment.TickCount64;
        Hide();
    }

    private void Menu_Deactivated(object? sender, EventArgs e) => HideMenu();

    private void Menu_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                HideMenu();
                e.Handled = true;
                break;
            case Key.Down:
                (Keyboard.FocusedElement as UIElement ?? this).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                e.Handled = true;
                break;
            case Key.Up:
                (Keyboard.FocusedElement as UIElement ?? this).MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous));
                e.Handled = true;
                break;
        }
    }

    private void Toggle_Click(object sender, RoutedEventArgs e) => HideThenRun(ToggleRequested);

    private void ScreenOff_Click(object sender, RoutedEventArgs e) => HideThenRun(ScreenOffRequested);

    private void Open_Click(object sender, RoutedEventArgs e) => HideThenRun(OpenRequested);

    private void Exit_Click(object sender, RoutedEventArgs e) => HideThenRun(ExitRequested);
}
