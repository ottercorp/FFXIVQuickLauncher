#nullable enable
using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Xaml.Converters
{
    public sealed class WorldStatusToBrushConverter : IValueConverter
    {
        private static readonly SolidColorBrush UnknownBrush = CreateFrozenBrush(38, 38, 38);
        private static readonly SolidColorBrush OnlineBrush = CreateFrozenBrush(0x21, 0x96, 0xF3);
        private static readonly SolidColorBrush ErrorBrush = CreateFrozenBrush(242, 24, 24);

        private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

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
