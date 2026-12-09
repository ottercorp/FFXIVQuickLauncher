#nullable enable

using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;
using XIVLauncher.Services;

namespace XIVLauncher.Avalonia.Controls
{
    public partial class FolderEntry : UserControl
    {
        public static readonly StyledProperty<string?> TextProperty =
            AvaloniaProperty.Register<FolderEntry, string?>(
                nameof(Text),
                defaultValue: null,
                defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<string?> DescriptionProperty =
            AvaloniaProperty.Register<FolderEntry, string?>(nameof(Description));

        public event EventHandler<TextChangedEventArgs>? TextChanged;

        public string? Text
        {
            get => GetValue(TextProperty);
            set => SetValue(TextProperty, value);
        }

        public string? Description
        {
            get => GetValue(DescriptionProperty);
            set => SetValue(DescriptionProperty, value);
        }

        public FolderEntry()
        {
            InitializeComponent();
        }

        private async void BrowseFolder_OnClick(object? sender, RoutedEventArgs e)
        {
            if (!AppServices.IsInitialized)
                return;

            var options = new FolderPickerOptions
            {
                Title = Description,
                EnsurePathExists = true,
            };

            if (!string.IsNullOrWhiteSpace(Text) && Directory.Exists(Text))
            {
                options.InitialDirectory = Text;
            }

            var selected = await AppServices.FilePicker.PickFolderAsync(options);
            if (!string.IsNullOrEmpty(selected))
            {
                Text = selected;
            }
        }

        private void TextBox_OnTextChanged(object? sender, TextChangedEventArgs e)
        {
            TextChanged?.Invoke(this, e);
        }
    }
}
