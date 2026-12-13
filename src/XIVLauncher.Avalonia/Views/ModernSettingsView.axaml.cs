#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Serilog;
using XIVLauncher.Common.Addon;
using XIVLauncher.Services;
using XIVLauncher.Settings;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    /// <summary>
    /// 现代模式专用设置视图（复用 SettingsControlViewModel，与传统 SettingsControl 视觉完全解耦）。
    /// </summary>
    public partial class ModernSettingsView : UserControl
    {
        private readonly List<ModernWallpaperItem> _wallpaperItems = ModernWallpaperItem.CreateDefaultItems();
        private bool _wallpaperGalleryBound;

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
                viewModel.PropertyChanged += OnViewModelPropertyChanged;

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
            RefreshWallpaperPickerState();
        }

        /// <summary>
        /// 解绑设置页中的壁纸缩略图引用，便于外部释放缓存位图。
        /// </summary>
        public void ReleaseWallpaperVisuals()
        {
            CurrentWallpaperPreviewImage.Source = null;
            if (_wallpaperGalleryBound)
            {
                WallpaperGalleryItemsControl.ItemsSource = null;
                _wallpaperGalleryBound = false;
            }
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(SettingsControlViewModel.SelectedModernThemeModeIndex)
                or nameof(SettingsControlViewModel.SelectedModernWallpaperIndex)
                or nameof(SettingsControlViewModel.ModernCustomWallpaperPath)
                or nameof(SettingsControlViewModel.SelectedUiStyleIndex))
            {
                RefreshWallpaperPickerState();
            }
        }

        private void EnsureWallpaperGalleryBound()
        {
            if (_wallpaperGalleryBound)
                return;

            WallpaperGalleryItemsControl.ItemsSource = _wallpaperItems;
            _wallpaperGalleryBound = true;
        }

        private void RefreshWallpaperPickerState()
        {
            if (ViewModel == null)
                return;

            var isDark = ViewModel.SelectedModernThemeModeIndex != (int)ModernThemeMode.Light;
            var selectedIndex = ViewModel.SelectedModernWallpaperIndex;
            var customPath = ViewModel.ModernCustomWallpaperPath;
            var isCustom = !string.IsNullOrWhiteSpace(customPath);

            foreach (var item in _wallpaperItems)
            {
                item.IsDarkTheme = isDark;
                item.IsSelected = !isCustom && item.Index == selectedIndex;
            }

            // 仅在界面与通用页可见时解码预览图，避免未打开该分类时的额外开销
            if (!SectionAppearancePanel.IsVisible || !ViewModel.IsModernUiSelected)
                return;

            EnsureWallpaperGalleryBound();

            if (isCustom)
            {
                var customPreview = ModernWallpaperItem.TryLoadCustomPreview(customPath, decodeWidth: 360);
                if (customPreview != null)
                {
                    CurrentWallpaperPreviewImage.Source = customPreview;
                    CurrentWallpaperTitleText.Text = "自定义图片";
                    CurrentWallpaperSubtitleText.Text = Path.GetFileName(customPath);
                    return;
                }
            }

            CurrentWallpaperPreviewImage.Source = ModernWallpaperItem.LoadThumbnail(selectedIndex, isDark, decodeWidth: 360);
            CurrentWallpaperTitleText.Text = ModernWallpaperItem.GetDisplayName(selectedIndex);
            CurrentWallpaperSubtitleText.Text = isDark
                ? "内置官方壁纸（深色主题）"
                : "内置官方壁纸（浅色主题）";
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

            if (index == 1)
                RefreshWallpaperPickerState();
        }

        private void WallpaperTileButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (ViewModel == null || sender is not Button { Tag: int index })
                return;

            ViewModel.SelectedModernWallpaperIndex = index;
            ViewModel.ModernCustomWallpaperPath = null;
        }

        private async void UploadWallpaperButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (ViewModel == null)
                return;

            try
            {
                var selectedPath = await AppServices.FilePicker.PickFileAsync(new FilePickerOptions
                {
                    Title = "选择自定义背景图片",
                    Filters =
                    [
                        new FilePickerFilter("图片文件 (*.png;*.jpg;*.jpeg;*.webp;*.bmp)", "*.png;*.jpg;*.jpeg;*.webp;*.bmp"),
                    ],
                });

                if (string.IsNullOrWhiteSpace(selectedPath))
                    return;

                // 预先校验图片能否正常解码，避免保存损坏或不受支持的文件
                if (ModernWallpaperItem.TryLoadCustomPreview(selectedPath, decodeWidth: 360) == null)
                {
                    AppServices.Dialog.Show(
                        "无法读取所选图片文件，请确认文件未损坏且为常见图片格式（PNG / JPG / WEBP / BMP）。",
                        "XIVLauncherCN",
                        DialogButtons.OK,
                        DialogIcon.Error);
                    return;
                }

                ViewModel.ModernCustomWallpaperPath = selectedPath;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "选择自定义背景图片失败");
                AppServices.Dialog.Show(
                    $"选择图片失败：{ex.Message}",
                    "XIVLauncherCN",
                    DialogButtons.OK,
                    DialogIcon.Error);
            }
        }

        private void ClearCustomWallpaperButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (ViewModel == null)
                return;

            ViewModel.ModernCustomWallpaperPath = null;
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
