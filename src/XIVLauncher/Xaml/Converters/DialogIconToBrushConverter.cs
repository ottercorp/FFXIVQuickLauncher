#nullable enable
using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using XIVLauncher.Services;

namespace XIVLauncher.Xaml.Converters;

/// <summary>
/// Converts <see cref="DialogIcon"/> to its corresponding foreground <see cref="Brush"/>.
/// </summary>
public sealed class DialogIconToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value switch
        {
            DialogIcon.Error => Brushes.Red,
            DialogIcon.Question => Brushes.DodgerBlue,
            DialogIcon.Warning => Brushes.Yellow,
            DialogIcon.Information => Brushes.DodgerBlue,
            _ => Brushes.Red,
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
