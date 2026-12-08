using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace XIVLauncher.Xaml.Behaviors;

/// <summary>
/// Attached behavior that enables dragging a <see cref="Window"/> by holding the left mouse button
/// while ignoring interactive child controls such as text boxes and buttons.
/// </summary>
public static class WindowDragBehavior
{
    public static readonly DependencyProperty EnableDragProperty =
        DependencyProperty.RegisterAttached(
            "EnableDrag",
            typeof(bool),
            typeof(WindowDragBehavior),
            new PropertyMetadata(false, OnEnableDragChanged));

    public static bool GetEnableDrag(DependencyObject obj) => (bool)obj.GetValue(EnableDragProperty);

    public static void SetEnableDrag(DependencyObject obj, bool value) => obj.SetValue(EnableDragProperty, value);

    private static void OnEnableDragChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element)
            return;

        element.MouseMove -= OnElementMouseMove;

        if ((bool)e.NewValue)
            element.MouseMove += OnElementMouseMove;
    }

    private static void OnElementMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
            return;

        if (IsInteractiveControl(e.OriginalSource as DependencyObject))
            return;

        var window = sender as Window ?? (sender is DependencyObject dep ? Window.GetWindow(dep) : null);
        if (window == null)
            return;

        try
        {
            window.DragMove();
        }
        catch (InvalidOperationException)
        {
            // DragMove throws if the primary mouse button is released before the call completes.
        }
    }

    private static bool IsInteractiveControl(DependencyObject source)
    {
        var current = source;
        while (current != null)
        {
            if (current is TextBoxBase or PasswordBox or ButtonBase or ScrollBar or Thumb or Slider)
                return true;

            current = current is Visual
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }
}
