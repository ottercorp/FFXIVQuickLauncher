#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;
using XIVLauncher.Services;

namespace XIVLauncher.Avalonia.Controls
{
    public partial class FileEntry : UserControl
    {
        public static readonly StyledProperty<string?> TextProperty =
            AvaloniaProperty.Register<FileEntry, string?>(
                nameof(Text),
                defaultValue: null,
                defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<string?> DescriptionProperty =
            AvaloniaProperty.Register<FileEntry, string?>(nameof(Description));

        public static readonly StyledProperty<string?> FiltersProperty =
            AvaloniaProperty.Register<FileEntry, string?>(nameof(Filters));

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

        public string? Filters
        {
            get => GetValue(FiltersProperty);
            set => SetValue(FiltersProperty, value);
        }

        public FileEntry()
        {
            InitializeComponent();
        }

        private async void BrowseFile_OnClick(object? sender, RoutedEventArgs e)
        {
            if (!AppServices.IsInitialized)
                return;

            var options = new FilePickerOptions
            {
                Title = Description,
                EnsurePathExists = true,
                Filters = ParseFilters(Filters),
            };

            if (!string.IsNullOrWhiteSpace(Text))
            {
                var dir = Path.GetDirectoryName(Text);
                if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                    options.InitialDirectory = dir;
            }

            var selected = await AppServices.FilePicker.PickFileAsync(options);
            if (!string.IsNullOrEmpty(selected))
            {
                Text = selected;
            }
        }

        private static IReadOnlyList<FilePickerFilter>? ParseFilters(string? filters)
        {
            if (string.IsNullOrWhiteSpace(filters))
                return null;

            var list = new List<FilePickerFilter>();
            var filterSets = filters.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            foreach (var filterSet in filterSets)
            {
                var parts = filterSet.Split(',', 2, StringSplitOptions.TrimEntries);
                if (parts.Length == 2)
                {
                    list.Add(new FilePickerFilter(parts[0], parts[1]));
                }
            }

            return list.Count > 0 ? list : null;
        }
    }
}
