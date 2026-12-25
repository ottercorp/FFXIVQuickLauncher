#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Serilog;
using XIVLauncher.Avalonia.Motion;
using XIVLauncher.Services;
using XIVLauncher.Settings;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views.Modern.Settings
{
    /// <summary>
    /// 现代设置页“界面与通用”独立懒加载分区：
    /// 仅在用户点击进入该分类时实例化，避免打开设置默认页时提前构建色盘、滑杆与 12 格壁纸墙。
    /// </summary>
    public partial class ModernAppearanceSettingsSection : UserControl
    {
        private static readonly HashSet<string> SupportedWallpaperExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".png", ".jpg", ".jpeg", ".webp", ".bmp",
        };

        private readonly List<ModernWallpaperItem> _wallpaperItems = ModernWallpaperItem.CreateDefaultItems();
        private readonly List<ModernAccentColorItem> _accentColorItems = ModernAccentColorItem.CreatePresetItems();
        private readonly SolidColorBrush _customAccentPreviewBrush = new();
        private readonly SolidColorBrush _customAccentPreviewForeground = new();

        private Color _customAccentDraftColor = ModernAccentPalette.ResolveBaseColor(ModernAccentColors.Default);
        private SettingsControlViewModel? _boundViewModel;
        private bool _isUpdatingCustomAccentHex;
        private bool _isSynchronizingCustomAccentHsv;
        private bool _wallpaperGalleryBound;
        private int _previewLoadGeneration;
        private Bitmap? _currentPreviewBitmap;
        private bool _pendingScrollToNoticeSettings;
        private int _noticeHighlightGeneration;

        private SettingsControlViewModel? ViewModel => DataContext as SettingsControlViewModel;

        public ModernAppearanceSettingsSection()
        {
            InitializeComponent();
            AccentColorItemsControl.ItemsSource = _accentColorItems;
            WallpaperSettingsPanel.AddHandler(DragDrop.DragEnterEvent, WallpaperSettingsPanel_OnDragOver);
            WallpaperSettingsPanel.AddHandler(DragDrop.DragOverEvent, WallpaperSettingsPanel_OnDragOver);
            WallpaperSettingsPanel.AddHandler(DragDrop.DragLeaveEvent, WallpaperSettingsPanel_OnDragLeave);
            WallpaperSettingsPanel.AddHandler(DragDrop.DropEvent, WallpaperSettingsPanel_OnDrop);
            DataContextChanged += OnDataContextChanged;
            LayoutUpdated += OnSectionLayoutUpdated;
        }

        public void RefreshState(bool animatePreview)
        {
            RefreshAccentColorPickerState();
            RefreshWallpaperPickerState(animatePreview);
        }

        /// <summary>
        /// 滚动定位到“通知列表”配置区域并短暂高亮提示当前位置。
        /// </summary>
        public void ScrollToNoticeSettings()
        {
            _pendingScrollToNoticeSettings = true;
            Dispatcher.UIThread.Post(TryExecutePendingNoticeScroll, DispatcherPriority.Loaded);
        }

        private void OnSectionLayoutUpdated(object? sender, EventArgs e)
        {
            if (_pendingScrollToNoticeSettings)
                TryExecutePendingNoticeScroll();
        }

        private void TryExecutePendingNoticeScroll()
        {
            if (!_pendingScrollToNoticeSettings)
                return;

            if (!NoticeSettingsSection.IsEffectivelyVisible || NoticeSettingsSection.Bounds.Height <= 0 || AppearanceScrollViewer.Bounds.Height <= 0)
                return;

            if (AppearanceScrollViewer.Content is not Visual scrollContent)
                return;

            if (NoticeSettingsSection.TransformToVisual(scrollContent) is not { } matrix)
                return;

            _pendingScrollToNoticeSettings = false;
            var topInContent = matrix.Transform(default).Y;
            var targetY = Math.Max(0.0, topInContent - 24.0);
            var maxScrollY = Math.Max(0.0, AppearanceScrollViewer.Extent.Height - AppearanceScrollViewer.Viewport.Height);
            AppearanceScrollViewer.Offset = new Vector(AppearanceScrollViewer.Offset.X, Math.Min(targetY, maxScrollY));
            TriggerNoticeSectionHighlight();
        }

        private void TriggerNoticeSectionHighlight()
        {
            var generation = Interlocked.Increment(ref _noticeHighlightGeneration);
            NoticeSettingsHighlight.Classes.Set("highlighted", true);
            _ = ClearNoticeSectionHighlightAsync(generation);
        }

        private async Task ClearNoticeSectionHighlightAsync(int generation)
        {
            try
            {
                await Task.Delay(2200).ConfigureAwait(false);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (Volatile.Read(ref _noticeHighlightGeneration) == generation)
                        NoticeSettingsHighlight.Classes.Set("highlighted", false);
                });
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "清除通知列表设置高亮态时出错");
            }
        }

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

        private void OnDataContextChanged(object? sender, EventArgs e)
        {
            if (_boundViewModel != null)
                _boundViewModel.PropertyChanged -= OnViewModelPropertyChanged;

            _boundViewModel = DataContext as SettingsControlViewModel;

            if (_boundViewModel != null)
            {
                _boundViewModel.PropertyChanged += OnViewModelPropertyChanged;
                RefreshState(animatePreview: false);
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

            SetCustomAccentHsv(CustomAccentSpectrum.HsvColor);
            UpdateCustomAccentDraft(e.NewColor);
        }

        private void CustomAccentSaturationSlider_OnColorChanged(object? sender, ColorChangedEventArgs e)
        {
            if (_isSynchronizingCustomAccentHsv)
                return;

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

            if (!ViewModel.IsModernUiSelected)
                return;

            EnsureWallpaperGalleryBound();

            if (isCustom)
            {
                CurrentWallpaperTitleText.Text = "自定义图片";
                CurrentWallpaperSubtitleText.Text = Path.GetFileName(customPath);
            }
            else
            {
                CurrentWallpaperTitleText.Text = ModernWallpaperItem.GetDisplayName(selectedIndex);
                CurrentWallpaperSubtitleText.Text = isDark
                    ? "内置官方壁纸（深色主题）"
                    : "内置官方壁纸（浅色主题）";
            }

            var generation = Interlocked.Increment(ref _previewLoadGeneration);
            var previewTask = ModernWallpaperItem.LoadPreviewAsync(selectedIndex, isDark, customPath);
            if (previewTask.IsCompletedSuccessfully)
            {
                ApplyPreviewBitmapWithCrossfade(previewTask.Result, animatePreview);
                return;
            }

            _ = ApplyPreviewAsync(previewTask, generation, animatePreview);
        }

        private async Task ApplyPreviewAsync(Task<Bitmap?> previewTask, int generation, bool animatePreview)
        {
            try
            {
                var bitmap = await previewTask.ConfigureAwait(false);
                if (Volatile.Read(ref _previewLoadGeneration) != generation)
                    return;

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (Volatile.Read(ref _previewLoadGeneration) == generation)
                        ApplyPreviewBitmapWithCrossfade(bitmap, animatePreview);
                });
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "异步加载壁纸预览失败");
            }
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
    }
}
