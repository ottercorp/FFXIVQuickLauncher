#nullable enable

using System;
using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Converters
{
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

            return AvaloniaProperty.UnsetValue;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
