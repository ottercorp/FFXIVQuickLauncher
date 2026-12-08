#nullable enable

using System;
using System.Windows;
using XIVLauncher.Common.Addon.Implementations;
using XIVLauncher.Common.Game.Patch;
using XIVLauncher.Windows;

namespace XIVLauncher.Services.Wpf
{
    public sealed class WpfWindowService : IWindowService
    {
        private readonly IUiDispatcher _dispatcher;
        private readonly IChangelogPresenter _changelogPresenter;
        private readonly Func<Window?> _mainWindowProvider;

        public WpfWindowService(
            IUiDispatcher dispatcher,
            IChangelogPresenter changelogPresenter,
            Func<Window?> mainWindowProvider)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _changelogPresenter = changelogPresenter ?? throw new ArgumentNullException(nameof(changelogPresenter));
            _mainWindowProvider = mainWindowProvider ?? throw new ArgumentNullException(nameof(mainWindowProvider));
        }

        public bool ShowFirstTimeSetup()
        {
            return _dispatcher.Invoke(() =>
            {
                var setup = new FirstTimeSetup();
                AttachOwnerIfVisible(setup);
                setup.ShowDialog();
                return setup.WasCompleted;
            });
        }

        public void ShowAdvancedSettings()
        {
            _dispatcher.Invoke(() =>
            {
                var window = new AdvancedSettingsWindow();
                AttachOwnerIfVisible(window);
                window.ShowDialog();
            });
        }

        public GenericAddon? ShowGenericAddonSetup(GenericAddon? existing = null)
        {
            return _dispatcher.Invoke(() =>
            {
                var window = new GenericAddonSetupWindow(existing);
                AttachOwnerIfVisible(window);
                window.ShowDialog();
                return window.Result;
            });
        }

        public void ShowChangelog(bool isUpdateNotice = false, string? text = null)
        {
            _changelogPresenter.ShowChangelog(text, isUpdateNotice);
        }

        public IProgressWindowHandle CreateGameRepairProgress(PatchVerifier verify)
        {
            if (verify == null)
                throw new ArgumentNullException(nameof(verify));

            return _dispatcher.Invoke(() =>
            {
                var window = new GameRepairProgressWindow(verify);
                AttachOwnerIfVisible(window);
                return (IProgressWindowHandle)new WpfProgressWindowHandle(window);
            });
        }

        public IProgressWindowHandle CreatePatchDownloadProgress(PatchManager patcher)
        {
            if (patcher == null)
                throw new ArgumentNullException(nameof(patcher));

            return _dispatcher.Invoke(() =>
            {
                var window = new PatchDownloadDialog(patcher);
                AttachOwnerIfVisible(window);
                return (IProgressWindowHandle)new WpfProgressWindowHandle(window);
            });
        }

        public IIntegrityCheckProgressHandle CreateIntegrityCheckProgress()
        {
            return _dispatcher.Invoke(() =>
            {
                var window = new IntegrityCheckProgressWindow();
                AttachOwnerIfVisible(window);
                return (IIntegrityCheckProgressHandle)new WpfIntegrityCheckProgressHandle(window);
            });
        }

        private void AttachOwnerIfVisible(Window window)
        {
            var owner = _mainWindowProvider();
            if (owner != null && owner.IsVisible)
                window.Owner = owner;
        }
    }
}
