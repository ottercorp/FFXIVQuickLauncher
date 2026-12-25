#nullable enable

using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using XIVLauncher.Avalonia.Views;
using XIVLauncher.Avalonia.Views.Modern.Dialogs;
using XIVLauncher.Common.Addon.Implementations;
using XIVLauncher.Common.Game.Patch;
using XIVLauncher.Services;

namespace XIVLauncher.Avalonia.Services
{
    public sealed class AvaloniaWindowService : IWindowService
    {
        private readonly IUiDispatcher _dispatcher;
        private readonly AvaloniaChangelogPresenter _changelogPresenter;
        private readonly Func<Window?> _windowProvider;

        public AvaloniaWindowService(
            IUiDispatcher dispatcher,
            AvaloniaChangelogPresenter changelogPresenter,
            Func<Window?> windowProvider)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _changelogPresenter = changelogPresenter ?? throw new ArgumentNullException(nameof(changelogPresenter));
            _windowProvider = windowProvider ?? throw new ArgumentNullException(nameof(windowProvider));
        }

        public bool ShowFirstTimeSetup()
        {
            return AvaloniaDispatcherBridge.RunSyncOnUiThread(ShowFirstTimeSetupCoreAsync);
        }

        public Task<bool> ShowFirstTimeSetupAsync()
        {
            return _dispatcher.InvokeAsync(ShowFirstTimeSetupCoreAsync);
        }

        public void ShowAdvancedSettings()
        {
            AvaloniaDispatcherBridge.RunSyncOnUiThread(ShowAdvancedSettingsCoreAsync);
        }

        public Task ShowAdvancedSettingsAsync()
        {
            return _dispatcher.InvokeAsync(ShowAdvancedSettingsCoreAsync);
        }

        public GenericAddon? ShowGenericAddonSetup(GenericAddon? existing = null)
        {
            return AvaloniaDispatcherBridge.RunSyncOnUiThread(() => ShowGenericAddonSetupCoreAsync(existing));
        }

        public Task<GenericAddon?> ShowGenericAddonSetupAsync(GenericAddon? existing = null)
        {
            return _dispatcher.InvokeAsync(() => ShowGenericAddonSetupCoreAsync(existing));
        }

        public void ShowChangelog(bool isUpdateNotice = false, string? text = null)
        {
            _changelogPresenter.ShowChangelog(text, isUpdateNotice);
        }

        public Task ShowChangelogAsync(bool isUpdateNotice = false, string? text = null)
        {
            return _changelogPresenter.ShowChangelogAsync(text, isUpdateNotice);
        }

        public IProgressWindowHandle CreateGameRepairProgress(PatchVerifier verify)
        {
            if (verify == null)
                throw new ArgumentNullException(nameof(verify));

            return _dispatcher.Invoke(() =>
            {
                Window window = ModernWindowTheme.IsModernActive()
                    ? new ModernGameRepairProgressWindow(verify)
                    : new GameRepairProgressWindow(verify);
                return (IProgressWindowHandle)new AvaloniaProgressWindowHandle(window);
            });
        }

        public IProgressWindowHandle CreatePatchDownloadProgress(PatchManager patcher)
        {
            if (patcher == null)
                throw new ArgumentNullException(nameof(patcher));

            return _dispatcher.Invoke(() =>
            {
                Window window = ModernWindowTheme.IsModernActive()
                    ? new ModernPatchDownloadDialog(patcher)
                    : new PatchDownloadDialog(patcher);
                return (IProgressWindowHandle)new AvaloniaProgressWindowHandle(window);
            });
        }

        public IIntegrityCheckProgressHandle CreateIntegrityCheckProgress()
        {
            return _dispatcher.Invoke(() =>
            {
                if (ModernWindowTheme.IsModernActive())
                {
                    var modernWindow = new ModernIntegrityCheckProgressWindow();
                    return (IIntegrityCheckProgressHandle)new AvaloniaIntegrityCheckProgressHandle(modernWindow, modernWindow.UpdateProgress);
                }

                var window = new IntegrityCheckProgressWindow();
                return (IIntegrityCheckProgressHandle)new AvaloniaIntegrityCheckProgressHandle(window);
            });
        }

        private async Task<bool> ShowFirstTimeSetupCoreAsync()
        {
            var setup = new FirstTimeSetupWindow();
            await ShowModalAsync(setup).ConfigureAwait(true);
            return setup.WasCompleted;
        }

        private async Task ShowAdvancedSettingsCoreAsync()
        {
            var window = new AdvancedSettingsWindow();
            await ShowModalAsync(window).ConfigureAwait(true);
        }

        private async Task<GenericAddon?> ShowGenericAddonSetupCoreAsync(GenericAddon? existing)
        {
            var window = new GenericAddonSetupWindow(existing);
            await ShowModalAsync(window).ConfigureAwait(true);
            return window.Result;
        }

        private async Task ShowModalAsync(Window window)
        {
            var owner = _windowProvider();
            if (owner != null && owner.IsVisible)
            {
                await window.ShowDialog(owner).ConfigureAwait(true);
                return;
            }

            var tcs = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnClosed(object? sender, EventArgs e)
            {
                window.Closed -= OnClosed;
                tcs.TrySetResult(null);
            }

            window.Closed += OnClosed;
            window.Show();
            await tcs.Task.ConfigureAwait(true);
        }
    }
}
