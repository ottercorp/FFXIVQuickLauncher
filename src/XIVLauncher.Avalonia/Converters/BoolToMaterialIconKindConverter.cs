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
                    && TryParseIconKind(parts[0], out var trueKind)
                    && TryParseIconKind(parts[1], out var falseKind))
                {
                    return flag ? trueKind : falseKind;
                }
            }

            return AvaloniaProperty.UnsetValue;
        }

        private static bool TryParseIconKind(string name, out MaterialIconKind kind)
        {
            switch (name.Trim().ToLowerInvariant())
            {
                case "login":
                    kind = MaterialIconKind.Login;
                    return true;
                case "needle":
                    kind = MaterialIconKind.Needle;
                    return true;
                default:
                    kind = default;
                    return false;
            }
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
