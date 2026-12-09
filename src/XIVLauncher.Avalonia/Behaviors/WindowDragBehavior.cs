#nullable enable

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace XIVLauncher.Avalonia.Behaviors
{
    /// <summary>
    /// Attached behavior enabling dragging a <see cref="Window"/> by pressing the primary mouse button
    /// on non-interactive regions.
    /// </summary>
    public static class WindowDragBehavior
    {
        public static readonly AttachedProperty<bool> EnableDragProperty =
            AvaloniaProperty.RegisterAttached<Control, bool>(
                "EnableDrag",
                typeof(WindowDragBehavior),
                defaultValue: false);

        static WindowDragBehavior()
        {
            EnableDragProperty.Changed.AddClassHandler<Control>(OnEnableDragChanged);
        }

        public static bool GetEnableDrag(Control element) => element.GetValue(EnableDragProperty);

        public static void SetEnableDrag(Control element, bool value) => element.SetValue(EnableDragProperty, value);

        private static void OnEnableDragChanged(Control control, AvaloniaPropertyChangedEventArgs e)
        {
            control.PointerPressed -= OnPointerPressed;

            if (e.NewValue is true)
            {
                control.PointerPressed += OnPointerPressed;
            }
        }

        private static void OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(sender as Visual).Properties.IsLeftButtonPressed)
                return;

            if (IsInteractiveControl(e.Source as Visual))
                return;

            var window = sender as Window
                ?? (sender is Visual visual ? TopLevel.GetTopLevel(visual) as Window : null);
            window?.BeginMoveDrag(e);
        }

        private static bool IsInteractiveControl(Visual? source)
        {
            var current = source;
            while (current != null)
            {
                if (current is TextBox
                    or Button
                    or CheckBox
                    or ComboBox
                    or ListBox
                    or ScrollBar
                    or Thumb
                    or Slider)
                {
                    return true;
                }

                current = current.GetVisualParent();
            }

            return false;
        }
    }
}
