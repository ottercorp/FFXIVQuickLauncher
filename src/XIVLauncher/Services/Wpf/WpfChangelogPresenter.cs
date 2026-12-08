#nullable enable

using System;
using System.Windows;
using XIVLauncher.Common;
using XIVLauncher.Common.Util;
using XIVLauncher.Windows;

namespace XIVLauncher.Services.Wpf
{
    public sealed class WpfChangelogPresenter : IChangelogPresenter
    {
        private readonly IUiDispatcher _dispatcher;
        private readonly Func<Window?> _mainWindowProvider;

        public WpfChangelogPresenter(IUiDispatcher dispatcher, Func<Window?> mainWindowProvider)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _mainWindowProvider = mainWindowProvider ?? throw new ArgumentNullException(nameof(mainWindowProvider));
        }

        public void ShowChangelog(string? changelogText = null, bool isUpdateNotice = false)
        {
            _dispatcher.Invoke(() =>
            {
                var window = new ChangelogWindow(EnvironmentSettings.IsPreRelease);
                window.ViewModel.UpdateVersion(AppUtil.GetAssemblyVersion());

                if (changelogText != null)
                    window.ViewModel.SetChangelog(changelogText, isUpdateNotice);
                else
                    window.ViewModel.IsUpdateNoticeVisible = isUpdateNotice;

                var owner = _mainWindowProvider();
                if (!isUpdateNotice && owner != null && owner.IsVisible)
                    window.Owner = owner;

                if (isUpdateNotice)
                    window.Show();
                else
                    window.ShowDialog();
            });
        }

        public void ShowUpdateNotice(string version, string? changelogText = null, Action? onClosed = null)
        {
            _dispatcher.Invoke(() =>
            {
                var window = new ChangelogWindow(EnvironmentSettings.IsPreRelease);
                window.ViewModel.UpdateVersion(version);

                if (changelogText != null)
                    window.ViewModel.SetChangelog(changelogText, isUpdateNotice: true);

                if (onClosed != null)
                    window.Closed += (_, _) => onClosed();

                window.Show();
            });
        }
    }
}
