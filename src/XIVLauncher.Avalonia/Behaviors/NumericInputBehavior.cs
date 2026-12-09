#nullable enable

using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace XIVLauncher.Avalonia.Behaviors
{
    /// <summary>
    /// Attached behavior for <see cref="TextBox"/> that restricts input to numeric values
    /// and clamps bounds on focus loss.
    /// </summary>
    public static class NumericInputBehavior
    {
        public static readonly AttachedProperty<bool> EnableProperty =
            AvaloniaProperty.RegisterAttached<TextBox, bool>(
                "Enable",
                typeof(NumericInputBehavior),
                defaultValue: false);

        public static readonly AttachedProperty<bool> AllowDecimalProperty =
            AvaloniaProperty.RegisterAttached<TextBox, bool>(
                "AllowDecimal",
                typeof(NumericInputBehavior),
                defaultValue: false);

        public static readonly AttachedProperty<double> MinimumProperty =
            AvaloniaProperty.RegisterAttached<TextBox, double>(
                "Minimum",
                typeof(NumericInputBehavior),
                defaultValue: 0d);

        public static readonly AttachedProperty<double> MaximumProperty =
            AvaloniaProperty.RegisterAttached<TextBox, double>(
                "Maximum",
                typeof(NumericInputBehavior),
                defaultValue: double.NaN);

        public static readonly AttachedProperty<double> DefaultValueProperty =
            AvaloniaProperty.RegisterAttached<TextBox, double>(
                "DefaultValue",
                typeof(NumericInputBehavior),
                defaultValue: 0d);

        static NumericInputBehavior()
        {
            EnableProperty.Changed.AddClassHandler<TextBox>(OnBehaviorAttached);
            AllowDecimalProperty.Changed.AddClassHandler<TextBox>(OnBehaviorAttached);
        }

        public static bool GetEnable(TextBox element) => element.GetValue(EnableProperty);
        public static void SetEnable(TextBox element, bool value) => element.SetValue(EnableProperty, value);

        public static bool GetAllowDecimal(TextBox element) => element.GetValue(AllowDecimalProperty);
        public static void SetAllowDecimal(TextBox element, bool value) => element.SetValue(AllowDecimalProperty, value);

        public static double GetMinimum(TextBox element) => element.GetValue(MinimumProperty);
        public static void SetMinimum(TextBox element, double value) => element.SetValue(MinimumProperty, value);

        public static double GetMaximum(TextBox element) => element.GetValue(MaximumProperty);
        public static void SetMaximum(TextBox element, double value) => element.SetValue(MaximumProperty, value);

        public static double GetDefaultValue(TextBox element) => element.GetValue(DefaultValueProperty);
        public static void SetDefaultValue(TextBox element, double value) => element.SetValue(DefaultValueProperty, value);

        private static void OnBehaviorAttached(TextBox textBox, AvaloniaPropertyChangedEventArgs e)
        {
            textBox.RemoveHandler(InputElement.TextInputEvent, OnTextInput);
            textBox.LostFocus -= OnLostFocus;

            textBox.AddHandler(InputElement.TextInputEvent, OnTextInput, RoutingStrategies.Tunnel);
            textBox.LostFocus += OnLostFocus;
        }

        private static void OnTextInput(object? sender, TextInputEventArgs e)
        {
            if (sender is not TextBox textBox || string.IsNullOrEmpty(e.Text))
                return;

            var proposed = GetProposedText(textBox, e.Text);
            if (!IsValidNumericText(proposed, GetAllowDecimal(textBox)))
            {
                e.Handled = true;
            }
        }

        private static void OnLostFocus(object? sender, RoutedEventArgs e)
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
            var selStart = Math.Min(textBox.SelectionStart, textBox.SelectionEnd);
            var selEnd = Math.Max(textBox.SelectionStart, textBox.SelectionEnd);
            selStart = Math.Clamp(selStart, 0, text.Length);
            selEnd = Math.Clamp(selEnd, selStart, text.Length);
            return text.Remove(selStart, selEnd - selStart).Insert(selStart, insertedText);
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
}
