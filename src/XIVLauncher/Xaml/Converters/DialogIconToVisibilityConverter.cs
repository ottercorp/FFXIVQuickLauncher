#nullable enable
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using XIVLauncher.Services;

namespace XIVLauncher.Xaml.Converters;

/// <summary>
/// Converts <see cref="DialogIcon"/> to <see cref="Visibility.Visible"/> when an icon is present, or <see cref="Visibility.Collapsed"/> otherwise.
/// </summary>
public sealed class DialogIconToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is DialogIcon icon && icon != DialogIcon.None
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
