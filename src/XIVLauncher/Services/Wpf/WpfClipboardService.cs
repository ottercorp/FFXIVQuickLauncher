#nullable enable

using System;
using System.Threading.Tasks;
using System.Windows;

namespace XIVLauncher.Services.Wpf
{
    public sealed class WpfClipboardService : IClipboardService
    {
        private readonly IUiDispatcher _dispatcher;

        public WpfClipboardService(IUiDispatcher dispatcher)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        }

        public void SetText(string text)
        {
            _dispatcher.Invoke(() => Clipboard.SetText(text));
        }

        public string? GetText()
        {
            return _dispatcher.Invoke(() => Clipboard.ContainsText() ? Clipboard.GetText() : null);
        }

        public Task SetTextAsync(string text)
        {
            if (_dispatcher.CheckAccess())
            {
                Clipboard.SetText(text);
                return Task.CompletedTask;
            }

            return _dispatcher.InvokeAsync(() => Clipboard.SetText(text));
        }

        public Task<string?> GetTextAsync()
        {
            if (_dispatcher.CheckAccess())
                return Task.FromResult(Clipboard.ContainsText() ? Clipboard.GetText() : null);

            return _dispatcher.InvokeAsync(() => Clipboard.ContainsText() ? Clipboard.GetText() : null);
        }
    }
}
