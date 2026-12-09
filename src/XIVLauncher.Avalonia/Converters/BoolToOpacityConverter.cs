#nullable enable

using System;
using System.Globalization;
using Avalonia.Data.Converters;

namespace XIVLauncher.Avalonia.Converters
{
    /// <summary>
    /// Converts a <see cref="bool"/> to an opacity value (<c>1.0</c> when <c>true</c>, <c>0.0</c> when <c>false</c>)
    /// to preserve layout space when hiding a control.
    /// </summary>
    public sealed class BoolToOpacityConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            var flag = value is true;
            if (parameter is string param && string.Equals(param, "Invert", StringComparison.OrdinalIgnoreCase))
            {
                flag = !flag;
            }

            return flag ? 1.0 : 0.0;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
