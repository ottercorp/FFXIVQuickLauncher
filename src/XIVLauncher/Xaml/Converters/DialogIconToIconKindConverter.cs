#nullable enable
using System;
using System.Globalization;
using System.Windows.Data;
using MaterialDesignThemes.Wpf;
using XIVLauncher.Services;

namespace XIVLauncher.Xaml.Converters;

/// <summary>
/// Converts <see cref="DialogIcon"/> to its corresponding <see cref="PackIconKind"/>.
/// </summary>
public sealed class DialogIconToIconKindConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value switch
        {
            DialogIcon.Error => PackIconKind.Error,
            DialogIcon.Question => PackIconKind.QuestionMarkCircle,
            DialogIcon.Warning => PackIconKind.Warning,
            DialogIcon.Information => PackIconKind.Information,
            _ => PackIconKind.AlertOctagon,
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
