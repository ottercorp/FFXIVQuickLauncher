#nullable enable

using System;
using System.Globalization;
using Avalonia.Data.Converters;
using XIVLauncher.Services;

namespace XIVLauncher.Avalonia.Converters
{
    /// <summary>
    /// Converts <see cref="DialogIcon"/> to <see cref="bool"/> for Avalonia <c>IsVisible</c>.
    /// </summary>
    public sealed class DialogIconToVisibilityConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is DialogIcon icon && icon != DialogIcon.None;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
