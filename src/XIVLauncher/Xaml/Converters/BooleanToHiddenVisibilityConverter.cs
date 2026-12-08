#nullable enable
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace XIVLauncher.Xaml.Converters;

/// <summary>
/// Converts <see cref="bool"/> to <see cref="Visibility.Visible"/> when true and <see cref="Visibility.Hidden"/> when false,
/// preserving layout space when hidden.
/// </summary>
public sealed class BooleanToHiddenVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is true ? Visibility.Visible : Visibility.Hidden;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is Visibility.Visible;
    }
}
