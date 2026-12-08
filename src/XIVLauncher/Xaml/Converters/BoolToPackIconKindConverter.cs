#nullable enable
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using MaterialDesignThemes.Wpf;

namespace XIVLauncher.Xaml.Converters;

/// <summary>
/// Converts a <see cref="bool"/> to a <see cref="PackIconKind"/> using a <c>TrueKind|FalseKind</c> parameter.
/// </summary>
public sealed class BoolToPackIconKindConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var flag = value is true;
        if (parameter is string param)
        {
            var parts = param.Split('|');
            if (parts.Length == 2
                && Enum.TryParse<PackIconKind>(parts[0].Trim(), ignoreCase: true, out var trueKind)
                && Enum.TryParse<PackIconKind>(parts[1].Trim(), ignoreCase: true, out var falseKind))
            {
                return flag ? trueKind : falseKind;
            }
        }

        return DependencyProperty.UnsetValue;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
