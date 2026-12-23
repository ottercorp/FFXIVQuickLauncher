#nullable enable

using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Serilog;
using XIVLauncher.Avalonia.Motion;
using XIVLauncher.Avalonia.Views.Modern.Settings;
using XIVLauncher.Common.Addon;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    /// <summary>
    /// 现代模式专用设置视图外壳：
    /// 复用 SettingsControlViewModel，并将最重的“界面与通用”分类（色盘、滑杆、12 格壁纸墙）拆为首次点击时才构建的懒加载子视图。
    /// </summary>
    public partial class ModernSettingsView : UserControl
    {
        private readonly Control[] _sectionPanels;
        private readonly Button[] _navButtons;
        private ModernAppearanceSettingsSection? _appearanceSection;
        private int _currentCategoryIndex;

        public event EventHandler? SettingsDismissed;
        public event EventHandler? CloseRequested;
        public event EventHandler? CloseMainWindowGracefully;

        private SettingsControlViewModel? ViewModel => DataContext as SettingsControlViewModel;

        public bool LastSaveChangedHeadlinesSource => ViewModel?.LastSaveChangedHeadlinesSource == true;

        public ModernSettingsView()
        {
            InitializeComponent();

            _sectionPanels =
            [
                SectionGamePanel,
                SectionAppearancePanel,
                SectionAutoLaunchPanel,
                SectionDalamudPanel,
                SectionPatchingPanel,
                SectionAboutPanel,
            ];

            _navButtons =
            [
                NavGameButton,
                NavAppearanceButton,
                NavAutoLaunchButton,
                NavDalamudButton,
                NavPatchingButton,
                NavAboutButton,
            ];

            NavButtonsStack.SizeChanged += (_, _) => SyncSidebarIndicator(_currentCategoryIndex);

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
            _appearanceSection?.RefreshState(animatePreview: false);
        }

        /// <summary>
        /// 解绑设置页中的壁纸缩略图引用，便于外部释放缓存位图。
        /// </summary>
        public void ReleaseWallpaperVisuals()
        {
            _appearanceSection?.ReleaseWallpaperVisuals();
        }

        private ModernAppearanceSettingsSection EnsureAppearanceSection()
        {
            if (_appearanceSection != null)
                return _appearanceSection;

            _appearanceSection = new ModernAppearanceSettingsSection();
            SectionAppearancePanel.Content = _appearanceSection;
            return _appearanceSection;
        }

        private void CategoryNavButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: string tagText } || !int.TryParse(tagText, out var index))
                return;

            SwitchCategory(index);
        }

        private void SwitchCategory(int index)
        {
            if (index < 0 || index >= _sectionPanels.Length)
                return;

            if (_currentCategoryIndex == index)
                return;

            _currentCategoryIndex = index;

            for (var i = 0; i < _navButtons.Length; i++)
                _navButtons[i].Classes.Set("active", i == index);

            SyncSidebarIndicator(index);

            if (index == 1)
                EnsureAppearanceSection().RefreshState(animatePreview: false);

            for (var i = 0; i < _sectionPanels.Length; i++)
                _sectionPanels[i].IsVisible = i == index;

            SectionTitleText.Text = GetCategoryTitle(index);
        }

        private void SyncSidebarIndicator(int index)
        {
            if (index < 0 || index >= _navButtons.Length)
                return;

            var targetButton = _navButtons[index];
            var targetY = targetButton.Bounds.Height > 0 ? targetButton.Bounds.Y : index * 44.0;
            var slot = ModernMotion.EnsureTransformSlot(SidebarActiveIndicator);
            slot.Translate.Y = targetY;
        }

        private static string GetCategoryTitle(int index) => index switch
        {
            0 => "游戏路径与启动参数",
            1 => "界面与通用设置",
            2 => "自动启动扩展程序",
            3 => "游戏内组件 (Dalamud)",
            4 => "游戏更新与补丁",
            5 => "关于 XIVLauncherCN",
            _ => "设置",
        };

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
