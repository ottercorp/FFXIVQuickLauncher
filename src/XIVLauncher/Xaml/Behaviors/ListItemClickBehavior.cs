#nullable enable
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace XIVLauncher.Xaml.Behaviors;

/// <summary>
/// Attached behavior for <see cref="ListBox"/>/<see cref="ListView"/> that executes a command with the clicked item's DataContext on left mouse up.
/// </summary>
public static class ListItemClickBehavior
{
    public static readonly DependencyProperty CommandProperty =
        DependencyProperty.RegisterAttached(
            "Command",
            typeof(ICommand),
            typeof(ListItemClickBehavior),
            new PropertyMetadata(null, OnCommandChanged));

    public static ICommand? GetCommand(DependencyObject obj) => (ICommand?)obj.GetValue(CommandProperty);
    public static void SetCommand(DependencyObject obj, ICommand? value) => obj.SetValue(CommandProperty, value);

    private static void OnCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element)
            return;

        element.MouseUp -= OnMouseUp;
        if (e.NewValue is ICommand)
            element.MouseUp += OnMouseUp;
    }

    private static void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || sender is not DependencyObject host)
            return;

        var itemContainer = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (itemContainer == null)
            return;

        var command = GetCommand(host);
        var item = itemContainer.DataContext;
        if (command?.CanExecute(item) == true)
            command.Execute(item);
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T match)
                return match;

            current = current is Visual
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }
}
