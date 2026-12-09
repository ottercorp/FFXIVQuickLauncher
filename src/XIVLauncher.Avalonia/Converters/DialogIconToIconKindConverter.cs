#nullable enable

using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Material.Icons;
using XIVLauncher.Services;

namespace XIVLauncher.Avalonia.Converters
{
    public sealed class DialogIconToIconKindConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value switch
            {
                DialogIcon.Error => MaterialIconKind.Error,
                DialogIcon.Question => MaterialIconKind.QuestionMarkCircle,
                DialogIcon.Warning => MaterialIconKind.Warning,
                DialogIcon.Information => MaterialIconKind.Information,
                _ => MaterialIconKind.AlertOctagon,
            };
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
