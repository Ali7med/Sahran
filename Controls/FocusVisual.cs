using System.Windows;
using System.Windows.Input;

namespace Sahran.Controls;

/// <summary>
/// "Focus ring only for the keyboard". A control that is clicked with the mouse keeps keyboard focus,
/// but its highlight is not shown (and so can't be left lit when the window or menu opens again).
/// Styles trigger on <see cref="IsVisibleProperty"/> instead of <c>IsKeyboardFocused</c>.
/// </summary>
internal static class FocusVisual
{
    public static readonly DependencyProperty IsVisibleProperty =
        DependencyProperty.RegisterAttached("IsVisible", typeof(bool), typeof(FocusVisual), new PropertyMetadata(false));

    public static bool GetIsVisible(DependencyObject element) => (bool)element.GetValue(IsVisibleProperty);

    public static void SetIsVisible(DependencyObject element, bool value) => element.SetValue(IsVisibleProperty, value);

    private static bool _lastInputWasKeyboard;

    public static void Register()
    {
        // handledEventsToo: a control that handles the event itself must not hide it from us.
        EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.PreviewKeyDownEvent,
            new KeyEventHandler((_, _) => _lastInputWasKeyboard = true), true);
        EventManager.RegisterClassHandler(typeof(UIElement), Mouse.PreviewMouseDownEvent,
            new MouseButtonEventHandler((_, _) => _lastInputWasKeyboard = false), true);

        EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.GotKeyboardFocusEvent,
            new KeyboardFocusChangedEventHandler((sender, e) =>
            {
                if (sender is DependencyObject element && ReferenceEquals(e.NewFocus, sender))
                    SetIsVisible(element, _lastInputWasKeyboard);
            }), true);
        EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.LostKeyboardFocusEvent,
            new KeyboardFocusChangedEventHandler((sender, e) =>
            {
                if (sender is DependencyObject element && ReferenceEquals(e.OldFocus, sender))
                    SetIsVisible(element, false);
            }), true);
    }
}
