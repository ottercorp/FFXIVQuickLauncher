#nullable enable

using System;
using System.Globalization;
using Avalonia.Data.Converters;

namespace XIVLauncher.Avalonia.Converters
{
    public sealed class InvertBoolConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is bool flag ? !flag : true;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is bool flag ? !flag : false;
        }
    }
}
