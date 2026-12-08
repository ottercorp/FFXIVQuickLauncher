#nullable enable
using System;
using System.Globalization;
using System.Windows.Data;
using MaterialDesignThemes.Wpf;

namespace XIVLauncher.Xaml.Converters;

/// <summary>
/// Converts a news item tag string to its corresponding <see cref="PackIconKind"/>.
/// </summary>
public sealed class NewsTagToIconKindConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value switch
        {
            "Important" => PackIconKind.AlertCircle,
            "Follow-up" => PackIconKind.InformationOutline,
            "DlError" => PackIconKind.LanDisconnect,
            _ => PackIconKind.Newspaper,
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
