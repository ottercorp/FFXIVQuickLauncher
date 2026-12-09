#nullable enable

using System;
using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Material.Icons;

namespace XIVLauncher.Avalonia.Converters
{
    /// <summary>
    /// Converts a <see cref="bool"/> to a <see cref="MaterialIconKind"/> using a <c>TrueKind|FalseKind</c> parameter.
    /// </summary>
    public sealed class BoolToMaterialIconKindConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            var flag = value is true;
            if (parameter is string param)
            {
                var parts = param.Split('|');
                if (parts.Length == 2
                    && Enum.TryParse<MaterialIconKind>(parts[0].Trim(), ignoreCase: true, out var trueKind)
                    && Enum.TryParse<MaterialIconKind>(parts[1].Trim(), ignoreCase: true, out var falseKind))
                {
                    return flag ? trueKind : falseKind;
                }
            }

            return AvaloniaProperty.UnsetValue;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
