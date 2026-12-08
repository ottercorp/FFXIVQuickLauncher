#nullable enable
using System.Windows;
using System.Windows.Input;

namespace XIVLauncher.Xaml.Behaviors;

/// <summary>
/// Attached behavior that executes bound commands on <see cref="UIElement.MouseEnter"/> and <see cref="UIElement.MouseLeave"/>.
/// </summary>
public static class HoverCommandBehavior
{
    public static readonly DependencyProperty MouseEnterCommandProperty =
        DependencyProperty.RegisterAttached(
            "MouseEnterCommand",
            typeof(ICommand),
            typeof(HoverCommandBehavior),
            new PropertyMetadata(null, OnMouseEnterCommandChanged));

    public static readonly DependencyProperty MouseEnterCommandParameterProperty =
        DependencyProperty.RegisterAttached(
            "MouseEnterCommandParameter",
            typeof(object),
            typeof(HoverCommandBehavior),
            new PropertyMetadata(null));

    public static readonly DependencyProperty MouseLeaveCommandProperty =
        DependencyProperty.RegisterAttached(
            "MouseLeaveCommand",
            typeof(ICommand),
            typeof(HoverCommandBehavior),
            new PropertyMetadata(null, OnMouseLeaveCommandChanged));

    public static readonly DependencyProperty MouseLeaveCommandParameterProperty =
        DependencyProperty.RegisterAttached(
            "MouseLeaveCommandParameter",
            typeof(object),
            typeof(HoverCommandBehavior),
            new PropertyMetadata(null));

    public static ICommand? GetMouseEnterCommand(DependencyObject obj) => (ICommand?)obj.GetValue(MouseEnterCommandProperty);
    public static void SetMouseEnterCommand(DependencyObject obj, ICommand? value) => obj.SetValue(MouseEnterCommandProperty, value);

    public static object? GetMouseEnterCommandParameter(DependencyObject obj) => obj.GetValue(MouseEnterCommandParameterProperty);
    public static void SetMouseEnterCommandParameter(DependencyObject obj, object? value) => obj.SetValue(MouseEnterCommandParameterProperty, value);

    public static ICommand? GetMouseLeaveCommand(DependencyObject obj) => (ICommand?)obj.GetValue(MouseLeaveCommandProperty);
    public static void SetMouseLeaveCommand(DependencyObject obj, ICommand? value) => obj.SetValue(MouseLeaveCommandProperty, value);

    public static object? GetMouseLeaveCommandParameter(DependencyObject obj) => obj.GetValue(MouseLeaveCommandParameterProperty);
    public static void SetMouseLeaveCommandParameter(DependencyObject obj, object? value) => obj.SetValue(MouseLeaveCommandParameterProperty, value);

    private static void OnMouseEnterCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element)
            return;

        element.MouseEnter -= OnMouseEnter;
        if (e.NewValue is ICommand)
            element.MouseEnter += OnMouseEnter;
    }

    private static void OnMouseLeaveCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element)
            return;

        element.MouseLeave -= OnMouseLeave;
        if (e.NewValue is ICommand)
            element.MouseLeave += OnMouseLeave;
    }

    private static void OnMouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is not DependencyObject d)
            return;

        var command = GetMouseEnterCommand(d);
        var parameter = GetMouseEnterCommandParameter(d);
        if (command?.CanExecute(parameter) == true)
            command.Execute(parameter);
    }

    private static void OnMouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is not DependencyObject d)
            return;

        var command = GetMouseLeaveCommand(d);
        var parameter = GetMouseLeaveCommandParameter(d);
        if (command?.CanExecute(parameter) == true)
            command.Execute(parameter);
    }
}
