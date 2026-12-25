#nullable enable

using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using XIVLauncher.Avalonia.Views;
using XIVLauncher.Avalonia.Views.Modern.Dialogs;
using XIVLauncher.Common;
using XIVLauncher.Common.Util;
using XIVLauncher.Services;

namespace XIVLauncher.Avalonia.Services
{
    public sealed class AvaloniaChangelogPresenter : IChangelogPresenter
    {
        private readonly IUiDispatcher _dispatcher;
        private readonly Func<Window?> _windowProvider;

        public AvaloniaChangelogPresenter(IUiDispatcher dispatcher, Func<Window?> windowProvider)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _windowProvider = windowProvider ?? throw new ArgumentNullException(nameof(windowProvider));
        }

        public void ShowChangelog(string? changelogText = null, bool isUpdateNotice = false)
        {
            if (isUpdateNotice)
            {
                _dispatcher.Invoke(() =>
                {
                    var window = CreateChangelogWindow(AppUtil.GetAssemblyVersion(), changelogText, isUpdateNotice: true);
                    window.Show();
                });
                return;
            }

            AvaloniaDispatcherBridge.RunSyncOnUiThread(() => ShowChangelogAsync(changelogText, isUpdateNotice: false));
        }

        public Task ShowChangelogAsync(string? changelogText = null, bool isUpdateNotice = false)
        {
            return _dispatcher.InvokeAsync(async () =>
            {
                var window = CreateChangelogWindow(AppUtil.GetAssemblyVersion(), changelogText, isUpdateNotice);

                if (isUpdateNotice)
                {
                    window.Show();
                    return;
                }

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
            });
        }

        public void ShowUpdateNotice(string version, string? changelogText = null, Action? onClosed = null)
        {
            _dispatcher.Invoke(() =>
            {
                var window = CreateChangelogWindow(version, changelogText, isUpdateNotice: true);
                if (onClosed != null)
                {
                    window.Closed += (_, _) => onClosed();
                }

                window.Show();
            });
        }

        private static Window CreateChangelogWindow(string version, string? changelogText, bool isUpdateNotice)
        {
            if (ModernWindowTheme.IsModernActive())
            {
                var modernWindow = new ModernChangelogWindow(EnvironmentSettings.IsPreRelease);
                modernWindow.ViewModel.UpdateVersion(version);

                if (changelogText != null)
                    modernWindow.ViewModel.SetChangelog(changelogText, isUpdateNotice);
                else
                    modernWindow.ViewModel.IsUpdateNoticeVisible = isUpdateNotice;

                return modernWindow;
            }

            var window = new ChangelogWindow(EnvironmentSettings.IsPreRelease);
            window.ViewModel.UpdateVersion(version);

            if (changelogText != null)
                window.ViewModel.SetChangelog(changelogText, isUpdateNotice);
            else
                window.ViewModel.IsUpdateNoticeVisible = isUpdateNotice;

            return window;
        }
    }
}
