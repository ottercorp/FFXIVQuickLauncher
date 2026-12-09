#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using XIVLauncher.Services;

namespace XIVLauncher.Avalonia.Services
{
    public sealed class AvaloniaFilePickerService : IFilePickerService
    {
        private readonly IUiDispatcher _dispatcher;
        private readonly Func<Window?> _windowProvider;

        public AvaloniaFilePickerService(IUiDispatcher dispatcher, Func<Window?> windowProvider)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _windowProvider = windowProvider ?? throw new ArgumentNullException(nameof(windowProvider));
        }

        public string? PickFile(FilePickerOptions? options = null)
        {
            return AvaloniaDispatcherBridge.RunSyncOnUiThread(() => PickFileCoreAsync(options));
        }

        public Task<string?> PickFileAsync(FilePickerOptions? options = null)
        {
            return _dispatcher.InvokeAsync(() => PickFileCoreAsync(options));
        }

        public string? PickFolder(FolderPickerOptions? options = null)
        {
            return AvaloniaDispatcherBridge.RunSyncOnUiThread(() => PickFolderCoreAsync(options));
        }

        public Task<string?> PickFolderAsync(FolderPickerOptions? options = null)
        {
            return _dispatcher.InvokeAsync(() => PickFolderCoreAsync(options));
        }

        private async Task<string?> PickFileCoreAsync(FilePickerOptions? options)
        {
            var storageProvider = ResolveStorageProvider();
            if (storageProvider == null || !storageProvider.CanOpen)
                return null;

            var pickerOptions = new FilePickerOpenOptions
            {
                AllowMultiple = false,
                Title = options?.Title,
            };

            if (!string.IsNullOrWhiteSpace(options?.InitialDirectory) && Directory.Exists(options.InitialDirectory))
            {
                pickerOptions.SuggestedStartLocation =
                    await storageProvider.TryGetFolderFromPathAsync(options.InitialDirectory).ConfigureAwait(true);
            }

            if (options?.Filters != null && options.Filters.Count > 0)
            {
                var fileTypes = new List<FilePickerFileType>();
                foreach (var filter in options.Filters)
                {
                    var patterns = ParseFilterPatterns(filter.Extensions);
                    if (patterns.Count > 0)
                    {
                        fileTypes.Add(new FilePickerFileType(filter.DisplayName)
                        {
                            Patterns = patterns,
                        });
                    }
                }

                if (fileTypes.Count > 0)
                    pickerOptions.FileTypeFilter = fileTypes;
            }

            var files = await storageProvider.OpenFilePickerAsync(pickerOptions).ConfigureAwait(true);
            return files.FirstOrDefault()?.TryGetLocalPath();
        }

        private async Task<string?> PickFolderCoreAsync(FolderPickerOptions? options)
        {
            var storageProvider = ResolveStorageProvider();
            if (storageProvider == null || !storageProvider.CanPickFolder)
                return null;

            var pickerOptions = new FolderPickerOpenOptions
            {
                AllowMultiple = false,
                Title = options?.Title,
            };

            if (!string.IsNullOrWhiteSpace(options?.InitialDirectory) && Directory.Exists(options.InitialDirectory))
            {
                pickerOptions.SuggestedStartLocation =
                    await storageProvider.TryGetFolderFromPathAsync(options.InitialDirectory).ConfigureAwait(true);
            }

            var folders = await storageProvider.OpenFolderPickerAsync(pickerOptions).ConfigureAwait(true);
            return folders.FirstOrDefault()?.TryGetLocalPath();
        }

        private IStorageProvider? ResolveStorageProvider()
        {
            var window = _windowProvider();
            return window != null ? TopLevel.GetTopLevel(window)?.StorageProvider : null;
        }

        private static List<string> ParseFilterPatterns(string? extensions)
        {
            var patterns = new List<string>();
            if (string.IsNullOrWhiteSpace(extensions))
                return patterns;

            var parts = extensions.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var raw in parts)
            {
                if (raw == "*" || raw == "*.*")
                {
                    patterns.Add("*.*");
                }
                else if (raw.StartsWith("*.", StringComparison.Ordinal))
                {
                    patterns.Add(raw);
                }
                else if (raw.StartsWith(".", StringComparison.Ordinal))
                {
                    patterns.Add("*" + raw);
                }
                else
                {
                    patterns.Add("*." + raw);
                }
            }

            return patterns;
        }
    }
}
