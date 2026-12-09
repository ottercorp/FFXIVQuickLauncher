#nullable enable

using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using XIVLauncher.Services;

namespace XIVLauncher.Avalonia.Services
{
    public sealed class AvaloniaClipboardService : IClipboardService
    {
        private readonly IUiDispatcher _dispatcher;
        private readonly Func<Window?> _windowProvider;

        public AvaloniaClipboardService(IUiDispatcher dispatcher, Func<Window?> windowProvider)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _windowProvider = windowProvider ?? throw new ArgumentNullException(nameof(windowProvider));
        }

        public void SetText(string text)
        {
            AvaloniaDispatcherBridge.RunSyncOnUiThread(() => SetTextCoreAsync(text));
        }

        public string? GetText()
        {
            return AvaloniaDispatcherBridge.RunSyncOnUiThread(GetTextCoreAsync);
        }

        public Task SetTextAsync(string text)
        {
            return _dispatcher.InvokeAsync(() => SetTextCoreAsync(text));
        }

        public Task<string?> GetTextAsync()
        {
            return _dispatcher.InvokeAsync(GetTextCoreAsync);
        }

        private async Task SetTextCoreAsync(string text)
        {
            var clipboard = ResolveClipboard();
            if (clipboard != null)
            {
                await clipboard.SetTextAsync(text).ConfigureAwait(true);
            }
        }

        private async Task<string?> GetTextCoreAsync()
        {
            var clipboard = ResolveClipboard();
            if (clipboard == null)
                return null;

            return await clipboard.TryGetTextAsync().ConfigureAwait(true);
        }

        private IClipboard? ResolveClipboard()
        {
            var window = _windowProvider();
            return window != null ? TopLevel.GetTopLevel(window)?.Clipboard : null;
        }
    }
}
