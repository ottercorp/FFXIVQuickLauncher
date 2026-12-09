#nullable enable

using System;
using System.Globalization;
using Avalonia.Data.Converters;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Converters
{
    /// <summary>
    /// Converts <see cref="DalamudOverlayState"/> to <see cref="bool"/> for Avalonia <c>IsVisible</c>
    /// (<see cref="DalamudOverlayState.Unavailable"/> -> true, or false when <c>Invert</c> is passed).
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

            return isUnavailable;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
