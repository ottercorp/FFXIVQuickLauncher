#nullable enable

using System;
using System.Windows;

namespace XIVLauncher.Services.Wpf
{
    public static class WpfServiceRegistry
    {
        private static Func<Window?> _mainWindowProvider = () => Application.Current?.MainWindow;

        public static void SetMainWindowProvider(Func<Window?> provider)
        {
            _mainWindowProvider = provider ?? throw new ArgumentNullException(nameof(provider));
        }

        public static Window? GetMainWindow()
        {
            return _mainWindowProvider();
        }

        public static void Initialize()
        {
            Func<Window?> windowAccessor = GetMainWindow;
            var dispatcher = new WpfUiDispatcher();
            var dialog = new WpfDialogService(dispatcher, windowAccessor);
            var lifetime = new WpfAppLifetime(dispatcher);
            var filePicker = new WpfFilePickerService(dispatcher, windowAccessor);
            var clipboard = new WpfClipboardService(dispatcher);
            var shell = new WpfShellService();
            var shortcut = new WpfShortcutService();
            var changelog = new WpfChangelogPresenter(dispatcher, windowAccessor);
            var windows = new WpfWindowService(dispatcher, changelog, windowAccessor);

            AppServices.Initialize(
                dialog,
                dispatcher,
                lifetime,
                filePicker,
                clipboard,
                shell,
                shortcut,
                changelog,
                windows);
        }
    }
}
