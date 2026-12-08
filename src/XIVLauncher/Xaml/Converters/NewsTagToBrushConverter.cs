#nullable enable
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace XIVLauncher.Xaml.Converters;

/// <summary>
/// Converts a news item tag string to a foreground <see cref="Brush"/>, falling back to <see cref="DependencyProperty.UnsetValue"/>.
/// </summary>
public sealed class NewsTagToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush FollowUpBrush = CreateFrozenBrush(0xFF, 0xB9, 0x00);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value switch
        {
            "Important" => Brushes.Red,
            "Follow-up" => FollowUpBrush,
            _ => DependencyProperty.UnsetValue,
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
