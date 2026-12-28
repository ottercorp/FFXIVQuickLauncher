#nullable enable

using System;

namespace XIVLauncher.Services
{
    public static class AppServices
    {
        private static IDialogService? _dialog;
        private static IUiDispatcher? _dispatcher;
        private static IAppLifetime? _lifetime;
        private static IFilePickerService? _filePicker;
        private static IClipboardService? _clipboard;
        private static IShellService? _shell;
        private static IShortcutService? _shortcut;
        private static IChangelogPresenter? _changelog;
        private static IWindowService? _windows;
        private static IPlatformService _platform = new DefaultPlatformService();
        private static IFontService _fonts = new DefaultFontService();

        public static bool IsInitialized { get; private set; }

        public static IDialogService Dialog => _dialog ?? throw NotInitializedException(nameof(Dialog));
        public static IUiDispatcher Dispatcher => _dispatcher ?? throw NotInitializedException(nameof(Dispatcher));
        public static IAppLifetime Lifetime => _lifetime ?? throw NotInitializedException(nameof(Lifetime));
        public static IFilePickerService FilePicker => _filePicker ?? throw NotInitializedException(nameof(FilePicker));
        public static IClipboardService Clipboard => _clipboard ?? throw NotInitializedException(nameof(Clipboard));
        public static IShellService Shell => _shell ?? throw NotInitializedException(nameof(Shell));
        public static IShortcutService Shortcut => _shortcut ?? throw NotInitializedException(nameof(Shortcut));
        public static IChangelogPresenter Changelog => _changelog ?? throw NotInitializedException(nameof(Changelog));
        public static IWindowService Windows => _windows ?? throw NotInitializedException(nameof(Windows));
        public static IPlatformService Platform => _platform;
        public static IFontService Fonts => _fonts;

        public static void Initialize(
            IDialogService dialog,
            IUiDispatcher dispatcher,
            IAppLifetime lifetime,
            IFilePickerService filePicker,
            IClipboardService clipboard,
            IShellService shell,
            IShortcutService shortcut,
            IChangelogPresenter changelog,
            IWindowService windows,
            IPlatformService? platform = null,
            IFontService? fonts = null)
        {
            _dialog = dialog ?? throw new ArgumentNullException(nameof(dialog));
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _lifetime = lifetime ?? throw new ArgumentNullException(nameof(lifetime));
            _filePicker = filePicker ?? throw new ArgumentNullException(nameof(filePicker));
            _clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
            _shell = shell ?? throw new ArgumentNullException(nameof(shell));
            _shortcut = shortcut ?? throw new ArgumentNullException(nameof(shortcut));
            _changelog = changelog ?? throw new ArgumentNullException(nameof(changelog));
            _windows = windows ?? throw new ArgumentNullException(nameof(windows));
            _platform = platform ?? new DefaultPlatformService();
            _fonts = fonts ?? new DefaultFontService();
            IsInitialized = true;
        }

        private static InvalidOperationException NotInitializedException(string serviceName)
        {
            return new InvalidOperationException(
                $"AppServices.{serviceName} was accessed before AppServices.Initialize() was called.");
        }
    }
}
