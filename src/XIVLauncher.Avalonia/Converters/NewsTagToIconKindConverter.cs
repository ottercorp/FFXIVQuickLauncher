#nullable enable

using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Material.Icons;

namespace XIVLauncher.Avalonia.Converters
{
    public sealed class NewsTagToIconKindConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value switch
            {
                "Important" => MaterialIconKind.AlertCircle,
                "Follow-up" => MaterialIconKind.InformationOutline,
                "DlError" => MaterialIconKind.LanDisconnect,
                _ => MaterialIconKind.Newspaper,
            };
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
