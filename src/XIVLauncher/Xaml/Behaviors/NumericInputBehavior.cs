using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace XIVLauncher.Xaml.Behaviors;

/// <summary>
/// Attached behavior for <see cref="TextBox"/> that restricts input to numeric values and enforces bounds on focus loss.
/// </summary>
public static class NumericInputBehavior
{
    public static readonly DependencyProperty AllowDecimalProperty =
        DependencyProperty.RegisterAttached(
            "AllowDecimal",
            typeof(bool),
            typeof(NumericInputBehavior),
            new PropertyMetadata(false, OnBehaviorPropertyChanged));

    public static readonly DependencyProperty MinimumProperty =
        DependencyProperty.RegisterAttached(
            "Minimum",
            typeof(double),
            typeof(NumericInputBehavior),
            new PropertyMetadata(0d));

    public static readonly DependencyProperty MaximumProperty =
        DependencyProperty.RegisterAttached(
            "Maximum",
            typeof(double),
            typeof(NumericInputBehavior),
            new PropertyMetadata(double.NaN));

    public static readonly DependencyProperty DefaultValueProperty =
        DependencyProperty.RegisterAttached(
            "DefaultValue",
            typeof(double),
            typeof(NumericInputBehavior),
            new PropertyMetadata(0d));

    public static bool GetAllowDecimal(DependencyObject obj) => (bool)obj.GetValue(AllowDecimalProperty);
    public static void SetAllowDecimal(DependencyObject obj, bool value) => obj.SetValue(AllowDecimalProperty, value);

    public static double GetMinimum(DependencyObject obj) => (double)obj.GetValue(MinimumProperty);
    public static void SetMinimum(DependencyObject obj, double value) => obj.SetValue(MinimumProperty, value);

    public static double GetMaximum(DependencyObject obj) => (double)obj.GetValue(MaximumProperty);
    public static void SetMaximum(DependencyObject obj, double value) => obj.SetValue(MaximumProperty, value);

    public static double GetDefaultValue(DependencyObject obj) => (double)obj.GetValue(DefaultValueProperty);
    public static void SetDefaultValue(DependencyObject obj, double value) => obj.SetValue(DefaultValueProperty, value);

    private static void OnBehaviorPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox textBox)
            return;

        textBox.PreviewTextInput -= OnPreviewTextInput;
        textBox.LostFocus -= OnLostFocus;
        DataObject.RemovePastingHandler(textBox, OnPasting);

        textBox.PreviewTextInput += OnPreviewTextInput;
        textBox.LostFocus += OnLostFocus;
        DataObject.AddPastingHandler(textBox, OnPasting);
    }

    private static void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (sender is not TextBox textBox)
            return;

        var proposed = GetProposedText(textBox, e.Text);
        if (!IsValidNumericText(proposed, GetAllowDecimal(textBox)))
            e.Handled = true;
    }

    private static void OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        if (sender is not TextBox textBox)
            return;

        if (!e.DataObject.GetDataPresent(DataFormats.Text))
        {
            e.CancelCommand();
            return;
        }

        var pastedText = e.DataObject.GetData(DataFormats.Text) as string ?? string.Empty;
        var proposed = GetProposedText(textBox, pastedText);
        if (!IsValidNumericText(proposed, GetAllowDecimal(textBox)))
            e.CancelCommand();
    }

    private static void OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBox textBox)
            return;

        var min = GetMinimum(textBox);
        var max = GetMaximum(textBox);
        var defaultVal = GetDefaultValue(textBox);

        if (!double.TryParse(textBox.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
        {
            value = defaultVal;
        }

        if (!double.IsNaN(min) && value < min)
            value = min;

        if (!double.IsNaN(max) && value > max)
            value = max;

        textBox.Text = value.ToString(CultureInfo.InvariantCulture);
    }

    private static string GetProposedText(TextBox textBox, string insertedText)
    {
        var text = textBox.Text ?? string.Empty;
        var start = Math.Clamp(textBox.SelectionStart, 0, text.Length);
        var length = Math.Clamp(textBox.SelectionLength, 0, text.Length - start);
        return text.Remove(start, length).Insert(start, insertedText);
    }

    private static bool IsValidNumericText(string text, bool allowDecimal)
    {
        if (string.IsNullOrEmpty(text))
            return true;

        var hasDecimalPoint = false;
        foreach (var ch in text)
        {
            if (char.IsDigit(ch))
                continue;

            if (allowDecimal && ch == '.' && !hasDecimalPoint)
            {
                hasDecimalPoint = true;
                continue;
            }

            return false;
        }

        return true;
    }
}
