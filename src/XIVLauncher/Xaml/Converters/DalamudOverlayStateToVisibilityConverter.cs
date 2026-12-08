#nullable enable
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Xaml.Converters;

/// <summary>
/// Converts <see cref="DalamudOverlayState"/> to <see cref="Visibility"/> (<see cref="DalamudOverlayState.Unavailable"/> -> Visible, or Collapsed when <c>Invert</c> is passed).
/// </summary>
public sealed class DalamudOverlayStateToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var isUnavailable = value is DalamudOverlayState.Unavailable;
        if (parameter is string param && param.Equals("Invert", StringComparison.OrdinalIgnoreCase))
        {
            isUnavailable = !isUnavailable;
        }

        return isUnavailable ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
