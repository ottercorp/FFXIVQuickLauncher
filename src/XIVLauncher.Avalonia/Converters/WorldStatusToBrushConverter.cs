#nullable enable

using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Converters
{
    public sealed class WorldStatusToBrushConverter : IValueConverter
    {
        private static readonly IImmutableBrush UnknownBrush = new SolidColorBrush(Color.FromRgb(38, 38, 38)).ToImmutable();
        private static readonly IImmutableBrush OnlineBrush = new SolidColorBrush(Color.FromRgb(0x21, 0x96, 0xF3)).ToImmutable();
        private static readonly IImmutableBrush ErrorBrush = new SolidColorBrush(Color.FromRgb(242, 24, 24)).ToImmutable();

        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is WorldStatusColorState state)
            {
                return state switch
                {
                    WorldStatusColorState.Online => OnlineBrush,
                    WorldStatusColorState.Offline => ErrorBrush,
                    WorldStatusColorState.Error => ErrorBrush,
                    _ => UnknownBrush,
                };
            }

            return UnknownBrush;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
