#nullable enable
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace XIVLauncher.Xaml.Converters;

/// <summary>
/// Converts <see cref="bool"/> to <see cref="Visibility.Visible"/> when true and <see cref="Visibility.Collapsed"/> when false.
/// Pass <c>Invert</c> as <c>ConverterParameter</c> to invert the conversion.
/// </summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var flag = value is true;
        if (IsInverted(parameter))
        {
            flag = !flag;
        }

        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var isVisible = value is Visibility.Visible;
        return IsInverted(parameter) ? !isVisible : isVisible;
    }

    private static bool IsInverted(object? parameter) =>
        parameter is string param && param.Equals("Invert", StringComparison.OrdinalIgnoreCase);
}
