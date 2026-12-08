#nullable enable

using System;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.WindowsAPICodePack.Dialogs;

namespace XIVLauncher.Services.Wpf
{
    public sealed class WpfFilePickerService : IFilePickerService
    {
        private readonly IUiDispatcher _dispatcher;
        private readonly Func<Window?> _mainWindowProvider;

        public WpfFilePickerService(IUiDispatcher dispatcher, Func<Window?> mainWindowProvider)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _mainWindowProvider = mainWindowProvider ?? throw new ArgumentNullException(nameof(mainWindowProvider));
        }

        public string? PickFile(FilePickerOptions? options = null)
        {
            return _dispatcher.Invoke(() => ShowFileDialog(options));
        }

        public Task<string?> PickFileAsync(FilePickerOptions? options = null)
        {
            return _dispatcher.CheckAccess()
                ? Task.FromResult(ShowFileDialog(options))
                : _dispatcher.InvokeAsync(() => ShowFileDialog(options));
        }

        public string? PickFolder(FolderPickerOptions? options = null)
        {
            return _dispatcher.Invoke(() => ShowFolderDialog(options));
        }

        public Task<string?> PickFolderAsync(FolderPickerOptions? options = null)
        {
            return _dispatcher.CheckAccess()
                ? Task.FromResult(ShowFolderDialog(options))
                : _dispatcher.InvokeAsync(() => ShowFolderDialog(options));
        }

        private string? ShowFileDialog(FilePickerOptions? options)
        {
            using var dialog = new CommonOpenFileDialog
            {
                Multiselect = false,
                IsFolderPicker = false,
                EnsurePathExists = options?.EnsurePathExists ?? true,
                Title = options?.Title,
            };

            if (!string.IsNullOrWhiteSpace(options?.InitialDirectory))
                dialog.InitialDirectory = options.InitialDirectory;

            if (options?.Filters != null)
            {
                foreach (var filter in options.Filters)
                {
                    dialog.Filters.Add(new CommonFileDialogFilter(filter.DisplayName, filter.Extensions));
                }
            }

            var result = ShowDialogWithOwnerFallback(dialog);
            return result == CommonFileDialogResult.Ok ? dialog.FileName : null;
        }

        private string? ShowFolderDialog(FolderPickerOptions? options)
        {
            using var dialog = new CommonOpenFileDialog
            {
                Multiselect = false,
                IsFolderPicker = true,
                EnsurePathExists = options?.EnsurePathExists ?? true,
                Title = options?.Title,
            };

            if (!string.IsNullOrWhiteSpace(options?.InitialDirectory))
                dialog.InitialDirectory = options.InitialDirectory;

            var result = ShowDialogWithOwnerFallback(dialog);
            return result == CommonFileDialogResult.Ok ? dialog.FileName : null;
        }

        private CommonFileDialogResult ShowDialogWithOwnerFallback(CommonOpenFileDialog dialog)
        {
            var owner = _mainWindowProvider() ?? Application.Current?.MainWindow;
            if (owner != null && owner.IsVisible)
                return dialog.ShowDialog(owner);

            return dialog.ShowDialog();
        }
    }
}
