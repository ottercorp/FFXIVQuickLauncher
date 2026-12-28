#nullable enable

using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using XIVLauncher.Services;

namespace XIVLauncher.Avalonia.Services
{
    public static class AvaloniaServiceRegistry
    {
        private static Func<Window?> _mainWindowProvider = ResolveDefaultMainWindow;
        private static IClassicDesktopStyleApplicationLifetime? _desktopLifetime;

        public static void SetMainWindowProvider(Func<Window?> provider)
        {
            _mainWindowProvider = provider ?? throw new ArgumentNullException(nameof(provider));
        }

        public static Window? GetMainWindow()
        {
            return _mainWindowProvider() ?? ResolveDefaultMainWindow();
        }

        public static Window? GetActiveOrMainWindow()
        {
            var lifetime = _desktopLifetime ?? Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
            if (lifetime != null)
            {
                var active = lifetime.Windows.FirstOrDefault(w => w.IsActive && w.IsVisible);
                if (active != null)
                    return active;
            }

            var main = GetMainWindow();
            if (main != null && main.IsVisible)
                return main;

            if (lifetime != null)
            {
                var visible = lifetime.Windows.FirstOrDefault(w => w.IsVisible);
                if (visible != null)
                    return visible;
            }

            return main;
        }

        public static void Initialize(IClassicDesktopStyleApplicationLifetime? desktopLifetime = null)
        {
            _desktopLifetime = desktopLifetime;

            Func<Window?> windowAccessor = GetActiveOrMainWindow;
            var dispatcher = new AvaloniaUiDispatcher();
            var dialog = new AvaloniaDialogService(dispatcher, windowAccessor);
            var lifetime = new AvaloniaAppLifetime(
                dispatcher,
                () => _desktopLifetime ?? Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime);
            var filePicker = new AvaloniaFilePickerService(dispatcher, windowAccessor);
            var clipboard = new AvaloniaClipboardService(dispatcher, windowAccessor);
            var shell = new AvaloniaShellService();
            var shortcut = PlatformRegistration.CreateShortcutService();
            var changelog = new AvaloniaChangelogPresenter(dispatcher, windowAccessor);
            var windows = new AvaloniaWindowService(dispatcher, changelog, windowAccessor);
            var platform = PlatformRegistration.CreatePlatformService();
            var fonts = new AvaloniaFontService();

            AppServices.Initialize(
                dialog,
                dispatcher,
                lifetime,
                filePicker,
                clipboard,
                shell,
                shortcut,
                changelog,
                windows,
                platform,
                fonts);
        }

        private static Window? ResolveDefaultMainWindow()
        {
            var lifetime = _desktopLifetime ?? Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
            return lifetime?.MainWindow;
        }
    }
}
