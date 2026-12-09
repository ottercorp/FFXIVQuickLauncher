#nullable enable

using System;
using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace XIVLauncher.Avalonia.Converters
{
    public sealed class NewsTagToBrushConverter : IValueConverter
    {
        private static readonly IImmutableBrush FollowUpBrush =
            new SolidColorBrush(Color.FromRgb(0xFF, 0xB9, 0x00)).ToImmutable();

        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value switch
            {
                "Important" => Brushes.Red,
                "Follow-up" => FollowUpBrush,
                _ => AvaloniaProperty.UnsetValue,
            };
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
