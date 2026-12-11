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
    /// <summary>
    /// 现代模式专用设置视图（复用 SettingsControlViewModel，与传统 SettingsControl 视觉完全解耦）。
    /// </summary>
    public partial class ModernSettingsView : UserControl
    {
        public event EventHandler? SettingsDismissed;
        public event EventHandler? CloseRequested;
        public event EventHandler? CloseMainWindowGracefully;

        private SettingsControlViewModel? ViewModel => DataContext as SettingsControlViewModel;

        public ModernSettingsView()
        {
            InitializeComponent();

            try
            {
                var viewModel = new SettingsControlViewModel();
                viewModel.SettingsDismissedRequested += (_, _) => SettingsDismissed?.Invoke(this, EventArgs.Empty);
                viewModel.CloseMainWindowRequested += (_, _) => CloseMainWindowGracefully?.Invoke(this, EventArgs.Empty);

                DataContext = viewModel;
                ReloadSettings();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "初始化现代设置视图失败");
            }
        }

        public void ReloadSettings()
        {
            ViewModel?.Load();
        }

        private void CategoryNavButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: string tagText } || !int.TryParse(tagText, out var index))
                return;

            SwitchCategory(index);
        }

        private void SwitchCategory(int index)
        {
            SectionGamePanel.IsVisible = index == 0;
            SectionAppearancePanel.IsVisible = index == 1;
            SectionAutoLaunchPanel.IsVisible = index == 2;
            SectionDalamudPanel.IsVisible = index == 3;
            SectionPatchingPanel.IsVisible = index == 4;
            SectionAboutPanel.IsVisible = index == 5;

            NavGameButton.Classes.Set("active", index == 0);
            NavAppearanceButton.Classes.Set("active", index == 1);
            NavAutoLaunchButton.Classes.Set("active", index == 2);
            NavDalamudButton.Classes.Set("active", index == 3);
            NavPatchingButton.Classes.Set("active", index == 4);
            NavAboutButton.Classes.Set("active", index == 5);

            SectionTitleText.Text = index switch
            {
                0 => "游戏路径与启动参数",
                1 => "界面与通用设置",
                2 => "自动启动扩展程序",
                3 => "游戏内组件 (Dalamud)",
                4 => "游戏更新与补丁",
                5 => "关于 XIVLauncherCN",
                _ => "设置",
            };
        }

        private void CloseSettingsButton_OnClick(object? sender, RoutedEventArgs e)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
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
