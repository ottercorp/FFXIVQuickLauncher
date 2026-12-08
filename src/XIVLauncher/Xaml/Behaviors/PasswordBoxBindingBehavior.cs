#nullable enable
using System.Windows;
using System.Windows.Controls;

namespace XIVLauncher.Xaml.Behaviors;

/// <summary>
/// Attached behavior enabling TwoWay MVVM binding on WPF <see cref="PasswordBox.Password"/>.
/// </summary>
public static class PasswordBoxBindingBehavior
{
    public static readonly DependencyProperty BindPasswordProperty =
        DependencyProperty.RegisterAttached(
            "BindPassword",
            typeof(bool),
            typeof(PasswordBoxBindingBehavior),
            new PropertyMetadata(false, OnBindPasswordChanged));

    public static readonly DependencyProperty PasswordProperty =
        DependencyProperty.RegisterAttached(
            "Password",
            typeof(string),
            typeof(PasswordBoxBindingBehavior),
            new FrameworkPropertyMetadata(
                string.Empty,
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                OnPasswordPropertyChanged));

    private static readonly DependencyProperty IsUpdatingProperty =
        DependencyProperty.RegisterAttached(
            "IsUpdating",
            typeof(bool),
            typeof(PasswordBoxBindingBehavior),
            new PropertyMetadata(false));

    public static bool GetBindPassword(DependencyObject obj) => (bool)obj.GetValue(BindPasswordProperty);
    public static void SetBindPassword(DependencyObject obj, bool value) => obj.SetValue(BindPasswordProperty, value);

    public static string GetPassword(DependencyObject obj) => (string)obj.GetValue(PasswordProperty);
    public static void SetPassword(DependencyObject obj, string? value) => obj.SetValue(PasswordProperty, value ?? string.Empty);

    private static bool GetIsUpdating(DependencyObject obj) => (bool)obj.GetValue(IsUpdatingProperty);
    private static void SetIsUpdating(DependencyObject obj, bool value) => obj.SetValue(IsUpdatingProperty, value);

    private static void OnBindPasswordChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not PasswordBox passwordBox)
            return;

        if ((bool)e.OldValue)
            passwordBox.PasswordChanged -= OnPasswordChanged;

        if ((bool)e.NewValue)
        {
            passwordBox.PasswordChanged -= OnPasswordChanged;
            passwordBox.PasswordChanged += OnPasswordChanged;

            var currentBound = GetPassword(passwordBox);
            if (!string.Equals(passwordBox.Password, currentBound, System.StringComparison.Ordinal))
            {
                SetIsUpdating(passwordBox, true);
                try
                {
                    passwordBox.Password = currentBound ?? string.Empty;
                }
                finally
                {
                    SetIsUpdating(passwordBox, false);
                }
            }
        }
    }

    private static void OnPasswordPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not PasswordBox passwordBox)
            return;

        if (GetIsUpdating(passwordBox))
            return;

        var newPassword = e.NewValue as string ?? string.Empty;
        if (string.Equals(passwordBox.Password, newPassword, System.StringComparison.Ordinal))
            return;

        passwordBox.PasswordChanged -= OnPasswordChanged;
        SetIsUpdating(passwordBox, true);
        try
        {
            passwordBox.Password = newPassword;
        }
        finally
        {
            SetIsUpdating(passwordBox, false);
            if (GetBindPassword(passwordBox))
                passwordBox.PasswordChanged += OnPasswordChanged;
        }
    }

    private static void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is not PasswordBox passwordBox || GetIsUpdating(passwordBox))
            return;

        SetIsUpdating(passwordBox, true);
        try
        {
            SetPassword(passwordBox, passwordBox.Password);
        }
        finally
        {
            SetIsUpdating(passwordBox, false);
        }
    }
}
