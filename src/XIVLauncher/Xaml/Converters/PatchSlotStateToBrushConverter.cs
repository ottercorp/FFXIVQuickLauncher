#nullable enable
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Xaml.Converters;

/// <summary>
/// Converts <see cref="PatchSlotState"/> to progress bar <see cref="Brush"/> values based on <c>ConverterParameter</c> (<c>Foreground</c> vs background/border).
/// </summary>
public sealed class PatchSlotStateToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is PatchSlotState.Downloading or PatchSlotState.Checking or PatchSlotState.Installing or PatchSlotState.Done)
        {
            return parameter is string role && role.Equals("Foreground", StringComparison.OrdinalIgnoreCase)
                ? Brushes.DodgerBlue
                : Brushes.LightSkyBlue;
        }

        return DependencyProperty.UnsetValue;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
