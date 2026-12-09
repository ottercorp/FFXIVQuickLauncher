#nullable enable

using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace XIVLauncher.Avalonia.Behaviors
{
    /// <summary>
    /// Attached behavior that executes bound commands on <see cref="InputElement.PointerEntered"/>
    /// and <see cref="InputElement.PointerExited"/>.
    /// </summary>
    public static class HoverCommandBehavior
    {
        public static readonly AttachedProperty<ICommand?> PointerEnteredCommandProperty =
            AvaloniaProperty.RegisterAttached<Control, ICommand?>(
                "PointerEnteredCommand",
                typeof(HoverCommandBehavior));

        public static readonly AttachedProperty<object?> PointerEnteredCommandParameterProperty =
            AvaloniaProperty.RegisterAttached<Control, object?>(
                "PointerEnteredCommandParameter",
                typeof(HoverCommandBehavior));

        public static readonly AttachedProperty<ICommand?> PointerExitedCommandProperty =
            AvaloniaProperty.RegisterAttached<Control, ICommand?>(
                "PointerExitedCommand",
                typeof(HoverCommandBehavior));

        public static readonly AttachedProperty<object?> PointerExitedCommandParameterProperty =
            AvaloniaProperty.RegisterAttached<Control, object?>(
                "PointerExitedCommandParameter",
                typeof(HoverCommandBehavior));

        static HoverCommandBehavior()
        {
            PointerEnteredCommandProperty.Changed.AddClassHandler<Control>(OnPointerEnteredCommandChanged);
            PointerExitedCommandProperty.Changed.AddClassHandler<Control>(OnPointerExitedCommandChanged);
        }

        public static ICommand? GetPointerEnteredCommand(Control element) =>
            element.GetValue(PointerEnteredCommandProperty);

        public static void SetPointerEnteredCommand(Control element, ICommand? value) =>
            element.SetValue(PointerEnteredCommandProperty, value);

        public static object? GetPointerEnteredCommandParameter(Control element) =>
            element.GetValue(PointerEnteredCommandParameterProperty);

        public static void SetPointerEnteredCommandParameter(Control element, object? value) =>
            element.SetValue(PointerEnteredCommandParameterProperty, value);

        public static ICommand? GetPointerExitedCommand(Control element) =>
            element.GetValue(PointerExitedCommandProperty);

        public static void SetPointerExitedCommand(Control element, ICommand? value) =>
            element.SetValue(PointerExitedCommandProperty, value);

        public static object? GetPointerExitedCommandParameter(Control element) =>
            element.GetValue(PointerExitedCommandParameterProperty);

        public static void SetPointerExitedCommandParameter(Control element, object? value) =>
            element.SetValue(PointerExitedCommandParameterProperty, value);

        private static void OnPointerEnteredCommandChanged(Control control, AvaloniaPropertyChangedEventArgs e)
        {
            control.PointerEntered -= OnPointerEntered;
            if (e.NewValue is ICommand)
            {
                control.PointerEntered += OnPointerEntered;
            }
        }

        private static void OnPointerExitedCommandChanged(Control control, AvaloniaPropertyChangedEventArgs e)
        {
            control.PointerExited -= OnPointerExited;
            if (e.NewValue is ICommand)
            {
                control.PointerExited += OnPointerExited;
            }
        }

        private static void OnPointerEntered(object? sender, PointerEventArgs e)
        {
            if (sender is not Control control)
                return;

            var command = GetPointerEnteredCommand(control);
            var parameter = GetPointerEnteredCommandParameter(control);
            if (command?.CanExecute(parameter) == true)
            {
                command.Execute(parameter);
            }
        }

        private static void OnPointerExited(object? sender, PointerEventArgs e)
        {
            if (sender is not Control control)
                return;

            var command = GetPointerExitedCommand(control);
            var parameter = GetPointerExitedCommandParameter(control);
            if (command?.CanExecute(parameter) == true)
            {
                command.Execute(parameter);
            }
        }
    }
}
