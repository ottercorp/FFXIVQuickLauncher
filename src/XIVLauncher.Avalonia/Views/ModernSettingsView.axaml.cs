#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Serilog;
using XIVLauncher.Avalonia.Motion;
using XIVLauncher.Common.Addon;
using XIVLauncher.Services;
using XIVLauncher.Settings;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    /// <summary>
    /// 现代模式专用设置视图（复用 SettingsControlViewModel，与传统 SettingsControl 视觉完全解耦）。
    /// 支持侧栏滑动高亮指示器、方向性分类页面切换与壁纸预览平滑淡变，全程可打断且遵循减少动态效果。
    /// </summary>
    public partial class ModernSettingsView : UserControl
    {
        private readonly List<ModernWallpaperItem> _wallpaperItems = ModernWallpaperItem.CreateDefaultItems();
        private readonly Control[] _sectionPanels;
        private readonly Button[] _navButtons;
        private bool _wallpaperGalleryBound;
        private int _currentCategoryIndex;
        private Bitmap? _currentPreviewBitmap;

        public event EventHandler? SettingsDismissed;
        public event EventHandler? CloseRequested;
        public event EventHandler? CloseMainWindowGracefully;

        private SettingsControlViewModel? ViewModel => DataContext as SettingsControlViewModel;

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

            // 窗口缩放时校准侧栏指示条位置
            NavButtonsStack.LayoutUpdated += (_, _) =>
            {
                if (TopLevel.GetTopLevel(this) != null)
                {
                    SyncSidebarIndicator(_currentCategoryIndex);
                }
            };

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
            RefreshWallpaperPickerState(animatePreview: false);
        }

        /// <summary>
        /// 解绑设置页中的壁纸缩略图引用，便于外部释放缓存位图。
        /// </summary>
        public void ReleaseWallpaperVisuals()
        {
            ModernMotion.CancelVisualAnimations(CurrentWallpaperPreviewOutgoing);
            CurrentWallpaperPreviewImage.Source = null;
            CurrentWallpaperPreviewOutgoing.Source = null;
            CurrentWallpaperPreviewOutgoing.IsVisible = false;
            _currentPreviewBitmap = null;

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
                RefreshWallpaperPickerState(animatePreview: true);
            }
        }

        private void EnsureWallpaperGalleryBound()
        {
            if (_wallpaperGalleryBound)
                return;

            WallpaperGalleryItemsControl.ItemsSource = _wallpaperItems;
            _wallpaperGalleryBound = true;
        }

        private void RefreshWallpaperPickerState(bool animatePreview = true)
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
            if (_currentCategoryIndex != 1 || !ViewModel.IsModernUiSelected)
                return;

            EnsureWallpaperGalleryBound();

            if (isCustom)
            {
                var customPreview = ModernWallpaperItem.TryLoadCustomPreview(customPath, decodeWidth: 360);
                if (customPreview != null)
                {
                    ApplyPreviewBitmapWithCrossfade(customPreview, animatePreview);
                    CurrentWallpaperTitleText.Text = "自定义图片";
                    CurrentWallpaperSubtitleText.Text = Path.GetFileName(customPath);
                    return;
                }
            }

            var builtInPreview = ModernWallpaperItem.LoadThumbnail(selectedIndex, isDark, decodeWidth: 360);
            ApplyPreviewBitmapWithCrossfade(builtInPreview, animatePreview);
            CurrentWallpaperTitleText.Text = ModernWallpaperItem.GetDisplayName(selectedIndex);
            CurrentWallpaperSubtitleText.Text = isDark
                ? "内置官方壁纸（深色主题）"
                : "内置官方壁纸（浅色主题）";
        }

        private void ApplyPreviewBitmapWithCrossfade(Bitmap? nextBitmap, bool animate)
        {
            var previousBitmap = _currentPreviewBitmap;
            _currentPreviewBitmap = nextBitmap;

            if (ReferenceEquals(previousBitmap, nextBitmap))
                return;

            CurrentWallpaperPreviewImage.Source = nextBitmap;

            if (!animate || previousBitmap == null || TopLevel.GetTopLevel(this) == null)
            {
                ModernMotion.CancelVisualAnimations(CurrentWallpaperPreviewOutgoing);
                CurrentWallpaperPreviewOutgoing.Source = null;
                CurrentWallpaperPreviewOutgoing.IsVisible = false;
                CurrentWallpaperPreviewOutgoing.Opacity = 0.0;
                return;
            }

            CurrentWallpaperPreviewOutgoing.Source = previousBitmap;
            CurrentWallpaperPreviewOutgoing.IsVisible = true;
            CurrentWallpaperPreviewOutgoing.Opacity = 1.0;

            ModernMotion.AnimateTo(
                CurrentWallpaperPreviewOutgoing,
                targetOpacity: 0.0,
                duration: ModernMotion.ContentSwapDuration,
                easing: ModernEasingKind.MicroEase,
                onCompleted: () =>
                {
                    CurrentWallpaperPreviewOutgoing.IsVisible = false;
                    CurrentWallpaperPreviewOutgoing.Source = null;
                });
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
            {
                _navButtons[i].Classes.Set("active", i == index);
            }

            SyncSidebarIndicator(index);

            // 直接切换设置分类面板与标题，不播放选项卡切换动效
            for (var i = 0; i < _sectionPanels.Length; i++)
            {
                _sectionPanels[i].IsVisible = i == index;
            }

            SectionTitleText.Text = GetCategoryTitle(index);

            if (index == 1)
                RefreshWallpaperPickerState(animatePreview: false);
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
