#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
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
        private static readonly HashSet<string> SupportedWallpaperExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".png", ".jpg", ".jpeg", ".webp", ".bmp",
        };
        private readonly List<ModernAccentColorItem> _accentColorItems = ModernAccentColorItem.CreatePresetItems();
        private Color _customAccentDraftColor = ModernAccentPalette.ResolveBaseColor(ModernAccentColors.Default);
        private readonly SolidColorBrush _customAccentPreviewBrush = new();
        private readonly SolidColorBrush _customAccentPreviewForeground = new();
        private bool _isUpdatingCustomAccentHex;
        private bool _isSynchronizingCustomAccentHsv;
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
            AccentColorItemsControl.ItemsSource = _accentColorItems;
            WallpaperSettingsPanel.AddHandler(DragDrop.DragEnterEvent, WallpaperSettingsPanel_OnDragOver);
            WallpaperSettingsPanel.AddHandler(DragDrop.DragOverEvent, WallpaperSettingsPanel_OnDragOver);
            WallpaperSettingsPanel.AddHandler(DragDrop.DragLeaveEvent, WallpaperSettingsPanel_OnDragLeave);
            WallpaperSettingsPanel.AddHandler(DragDrop.DropEvent, WallpaperSettingsPanel_OnDrop);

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
            RefreshAccentColorPickerState();
            RefreshWallpaperPickerState(animatePreview: false);
        }

        /// <summary>
        /// 解绑设置页中的壁纸缩略图引用，便于外部释放缓存位图。
        /// </summary>
        public void ReleaseWallpaperVisuals()
        {
            SetWallpaperDropFeedback(false);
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
            if (e.PropertyName == nameof(SettingsControlViewModel.SelectedModernAccentColor))
            {
                RefreshAccentColorPickerState();
                return;
            }

            if (e.PropertyName is nameof(SettingsControlViewModel.SelectedModernThemeModeIndex)
                or nameof(SettingsControlViewModel.SelectedModernWallpaperIndex)
                or nameof(SettingsControlViewModel.ModernCustomWallpaperPath)
                or nameof(SettingsControlViewModel.SelectedUiStyleIndex))
            {
                RefreshWallpaperPickerState(animatePreview: true);
            }
        }

        private void RefreshAccentColorPickerState()
        {
            if (ViewModel == null)
                return;

            var selectedHex = ModernAccentColors.Normalize(ViewModel.SelectedModernAccentColor);
            var isPresetSelected = false;
            foreach (var item in _accentColorItems)
            {
                var isSelected = string.Equals(item.Hex, selectedHex, StringComparison.OrdinalIgnoreCase);
                item.IsSelected = isSelected;
                isPresetSelected |= isSelected;
            }

            var isCustomSelected = !isPresetSelected;
            CustomAccentButton.Classes.Set("selected", isCustomSelected);
            CustomAccentCheck.IsVisible = isCustomSelected;
        }

        private void AccentColorButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (ViewModel == null || sender is not Button { Tag: string hex })
                return;

            ViewModel.SelectedModernAccentColor = hex;
        }

        private void CustomAccentFlyout_OnOpened(object? sender, EventArgs e)
        {
            if (ViewModel == null)
                return;

            var currentColor = ModernAccentPalette.ResolveBaseColor(ViewModel.SelectedModernAccentColor);
            SetCustomAccentHsv(new HsvColor(currentColor));
            UpdateCustomAccentDraft(currentColor);
        }

        private void CustomAccentSpectrum_OnColorChanged(object? sender, ColorChangedEventArgs e)
        {
            if (_isSynchronizingCustomAccentHsv)
                return;

            // ColorSpectrum 不会把隐藏分量的变化自动回推给滑杆，手动同步以保证饱和度始终一致。
            SetCustomAccentHsv(CustomAccentSpectrum.HsvColor);
            UpdateCustomAccentDraft(e.NewColor);
        }

        private void CustomAccentSaturationSlider_OnColorChanged(object? sender, ColorChangedEventArgs e)
        {
            if (_isSynchronizingCustomAccentHsv)
                return;

            // 亮度位于圆盘半径上，滑杆修改的饱和度必须同步回 ColorSpectrum，圆盘才会按新饱和度着色。
            SetCustomAccentHsv(CustomAccentSaturationSlider.HsvColor);
            UpdateCustomAccentDraft(e.NewColor);
        }

        private void SetCustomAccentHsv(HsvColor hsv)
        {
            _isSynchronizingCustomAccentHsv = true;
            try
            {
                CustomAccentSpectrum.HsvColor = hsv;
                CustomAccentSaturationSlider.HsvColor = hsv;
            }
            finally
            {
                _isSynchronizingCustomAccentHsv = false;
            }
        }

        private void UpdateCustomAccentDraft(Color color)
        {
            _customAccentDraftColor = Color.FromArgb(255, color.R, color.G, color.B);
            UpdateCustomAccentPreview(_customAccentDraftColor);
            _isUpdatingCustomAccentHex = true;
            try
            {
                CustomAccentHexTextBox.Text = ModernAccentPalette.FormatHex(_customAccentDraftColor);
            }
            finally
            {
                _isUpdatingCustomAccentHex = false;
            }
        }

        private void UpdateCustomAccentPreview(Color color)
        {
            _customAccentPreviewBrush.Color = color;
            _customAccentPreviewForeground.Color = ModernAccentPalette.GetContrastColor(color);
            CustomAccentApplyButton.Background = _customAccentPreviewBrush;
            CustomAccentApplyButton.Foreground = _customAccentPreviewForeground;
        }

        private void CustomAccentHexTextBox_OnTextChanged(object? sender, TextChangedEventArgs e)
        {
            if (_isUpdatingCustomAccentHex)
                return;

            if (!ModernAccentColors.TryNormalize(CustomAccentHexTextBox.Text, out var normalized) ||
                !Color.TryParse(normalized, out var parsed))
                return;

            var opaque = Color.FromArgb(255, parsed.R, parsed.G, parsed.B);
            if (_customAccentDraftColor == opaque)
                return;

            _customAccentDraftColor = opaque;
            UpdateCustomAccentPreview(opaque);
            SetCustomAccentHsv(new HsvColor(opaque));
        }

        private void CustomAccentHexTextBox_OnLostFocus(object? sender, RoutedEventArgs e)
        {
            UpdateCustomAccentDraft(_customAccentDraftColor);
        }

        private void CustomAccentHexTextBox_OnKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter)
                return;

            e.Handled = true;
            CustomAccentApply_OnClick(sender, e);
        }

        private void CustomAccentApply_OnClick(object? sender, RoutedEventArgs e)
        {
            if (ViewModel != null)
                ViewModel.SelectedModernAccentColor = ModernAccentPalette.FormatHex(_customAccentDraftColor);

            if (CustomAccentButton.Flyout is Flyout flyout)
                flyout.Hide();
        }

        private void CustomAccentCancel_OnClick(object? sender, RoutedEventArgs e)
        {
            if (CustomAccentButton.Flyout is Flyout flyout)
                flyout.Hide();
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

                ApplyCustomWallpaperPath(selectedPath);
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

        private void WallpaperSettingsPanel_OnDragOver(object? sender, DragEventArgs e)
        {
            var isSupported = TryGetDroppedWallpaperPath(e, out _);
            e.DragEffects = isSupported ? DragDropEffects.Copy : DragDropEffects.None;
            SetWallpaperDropFeedback(isSupported);
            e.Handled = true;
        }

        private void WallpaperSettingsPanel_OnDragLeave(object? sender, DragEventArgs e)
        {
            SetWallpaperDropFeedback(false);
            e.Handled = true;
        }

        private void WallpaperSettingsPanel_OnDrop(object? sender, DragEventArgs e)
        {
            SetWallpaperDropFeedback(false);
            if (!TryGetDroppedWallpaperPath(e, out var droppedPath))
                return;

            e.Handled = true;
            if (ViewModel == null)
                return;

            try
            {
                ApplyCustomWallpaperPath(droppedPath);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "应用拖入的自定义背景图片失败");
                AppServices.Dialog.Show(
                    $"应用图片失败：{ex.Message}",
                    "XIVLauncherCN",
                    DialogButtons.OK,
                    DialogIcon.Error);
            }
        }

        private bool ApplyCustomWallpaperPath(string selectedPath)
        {
            if (ViewModel == null)
                return false;

            // 预先校验图片能否正常解码，避免保存损坏或不受支持的文件
            if (ModernWallpaperItem.TryLoadCustomPreview(selectedPath, decodeWidth: 360) == null)
            {
                AppServices.Dialog.Show(
                    "无法读取图片文件，请确认文件未损坏且为常见图片格式（PNG / JPG / WEBP / BMP）。",
                    "XIVLauncherCN",
                    DialogButtons.OK,
                    DialogIcon.Error);
                return false;
            }

            ViewModel.ModernCustomWallpaperPath = selectedPath;
            return true;
        }

        private static bool TryGetDroppedWallpaperPath(DragEventArgs e, out string path)
        {
            path = string.Empty;
            var files = e.DataTransfer.TryGetFiles();
            if (files == null)
                return false;

            foreach (var item in files)
            {
                if (item is not IStorageFile)
                    continue;

                var localPath = item.TryGetLocalPath();
                if (string.IsNullOrWhiteSpace(localPath) || !IsSupportedWallpaperPath(localPath))
                    continue;

                path = localPath;
                return true;
            }

            return false;
        }

        private static bool IsSupportedWallpaperPath(string path) =>
            Path.GetExtension(path) is { Length: > 0 } extension &&
            SupportedWallpaperExtensions.Contains(extension);

        private void SetWallpaperDropFeedback(bool isActive)
        {
            WallpaperPreviewCard.Classes.Set("modern-drop-active", isActive);
            WallpaperDropHint.IsVisible = isActive;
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
