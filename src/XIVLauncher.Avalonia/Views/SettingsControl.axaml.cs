#nullable enable

using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Serilog;
using XIVLauncher.Common.Addon;
using XIVLauncher.Services;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    public partial class SettingsControl : UserControl
    {
        public event EventHandler? SettingsDismissed;
        public event EventHandler? CloseMainWindowGracefully;

        private SettingsControlViewModel? ViewModel => DataContext as SettingsControlViewModel;

        public SettingsControl()
        {
            InitializeComponent();

            try
            {
                var viewModel = new SettingsControlViewModel();
                viewModel.SettingsDismissedRequested += OnSettingsDismissedRequested;
                viewModel.CloseMainWindowRequested += OnCloseMainWindowRequested;

                DataContext = viewModel;
                ReloadSettings();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Could not initialize SettingsControl");
                if (AppServices.IsInitialized)
                {
                    var result = AppServices.Dialog.Show(
                        "初始化设置失败，是否初始化默认设置并重新启动FFXIVLauncher？",
                        "XIVLauncherCN",
                        DialogButtons.YesNo,
                        DialogIcon.Error);
                    if (result == DialogResult.Yes)
                    {
                        App.ResetConfig();
                        Environment.Exit(0);
                    }
                }
            }
        }

        public bool LastSaveChangedHeadlinesSource => ViewModel?.LastSaveChangedHeadlinesSource == true;

        public void ReloadSettings()
        {
            ViewModel?.Load();
        }

        private void OnSettingsDismissedRequested(object? sender, EventArgs e)
        {
            SettingsDismissed?.Invoke(this, EventArgs.Empty);
        }

        private void OnCloseMainWindowRequested(object? sender, EventArgs e)
        {
            CloseMainWindowGracefully?.Invoke(this, EventArgs.Empty);
        }

        private void AddonCheckBox_OnClick(object? sender, RoutedEventArgs e)
        {
            ViewModel?.SaveAddonListCommand.Execute(null);
        }

        private void AddonName_OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;

            if (sender is Control { DataContext: AddonEntry entry } &&
                ViewModel?.EditAddonCommand.CanExecute(entry) == true)
            {
                ViewModel.EditAddonCommand.Execute(entry);
                e.Handled = true;
            }
        }

        private void I18nCta_OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;

            ViewModel?.OpenI18nCommand.Execute(null);
            e.Handled = true;
        }

        private void VersionText_OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;

            if (ViewModel?.ShowChangelogCommand.CanExecute(null) == true)
            {
                ViewModel.ShowChangelogCommand.Execute(null);
                e.Handled = true;
            }
        }

        private void LicenseText_OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;

            ViewModel?.OpenLicenseCommand.Execute(null);
            e.Handled = true;
        }

        private void LogoImage_OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;

            if (ViewModel?.LogoClickCommand.CanExecute(null) == true)
            {
                ViewModel.LogoClickCommand.Execute(null);
                e.Handled = true;
            }
        }
    }
}
