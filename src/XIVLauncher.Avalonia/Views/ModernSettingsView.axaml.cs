#nullable enable

using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Serilog;
using XIVLauncher.Avalonia.Motion;
using XIVLauncher.Avalonia.Views.Modern.Settings;
using XIVLauncher.Common.Addon;
using XIVLauncher.Common.Addon.Implementations;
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
        private SettingsControlViewModel? _boundViewModel;
        private ModernAppearanceSettingsSection? _appearanceSection;
        private GenericAddonSetupWindowViewModel? _activeAddonEditorVm;
        private AddonEntry? _editingAddonEntry;
        private AdvancedSettingsViewModel? _activeAdvancedSettingsVm;
        private int _currentCategoryIndex;

        public event EventHandler? SettingsSaved;
        public event EventHandler? CloseRequested;
        public event EventHandler? CloseMainWindowGracefully;

        private SettingsControlViewModel? ViewModel => DataContext as SettingsControlViewModel;
        private bool IsInlineSubPageOpen => _activeAddonEditorVm != null || _activeAdvancedSettingsVm != null;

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
            AutoLaunchListBox.AddHandler(PointerPressedEvent, AutoLaunchListBox_OnPointerPressed, RoutingStrategies.Tunnel);
            DataContextChanged += OnDataContextChanged;

            try
            {
                var viewModel = new SettingsControlViewModel();
                viewModel.SettingsDismissedRequested += (_, _) => SettingsSaved?.Invoke(this, EventArgs.Empty);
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
            CloseAutoLaunchEditor();
            CloseAdvancedSettingsInline();
            ViewModel?.Load();
            _appearanceSection?.RefreshState(animatePreview: false);
            UpdateSaveSettingsButtonState();
        }

        private void OnDataContextChanged(object? sender, EventArgs e)
        {
            if (_boundViewModel != null)
                _boundViewModel.PropertyChanged -= OnViewModelPropertyChanged;

            _boundViewModel = ViewModel;

            if (_boundViewModel != null)
                _boundViewModel.PropertyChanged += OnViewModelPropertyChanged;

            UpdateSaveSettingsButtonState();
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(SettingsControlViewModel.HasUnsavedChanges))
                UpdateSaveSettingsButtonState();
        }

        /// <summary>
        /// 同步左侧“保存设置”按钮的可用状态与关闭按钮提示：
        /// 内嵌子页面（自动启动新增/编辑、高级设置）使用独立保存逻辑，打开期间临时禁用外层保存以防未确认内容被丢弃。
        /// </summary>
        private void UpdateSaveSettingsButtonState()
        {
            var isSubPageOpen = IsInlineSubPageOpen;
            var hasUnsavedChanges = ViewModel?.HasUnsavedChanges == true;
            SaveSettingsButton.IsEnabled = !isSubPageOpen && hasUnsavedChanges;
            ToolTip.SetTip(
                SaveSettingsButton,
                isSubPageOpen ? "请先在当前子页面确认或取消后再保存设置" : null);
            ToolTip.SetShowOnDisabled(SaveSettingsButton, isSubPageOpen);
            ToolTip.SetTip(
                CloseSettingsButton,
                hasUnsavedChanges ? "关闭设置（不保存修改）" : "关闭设置");
        }

        /// <summary>
        /// 切换到“界面与通用”分类并滚动定位到“通知列表”配置区域。
        /// </summary>
        public void NavigateToNoticeSettings()
        {
            SwitchCategory(1);
            EnsureAppearanceSection().ScrollToNoticeSettings();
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

            CloseAutoLaunchEditor();
            CloseAdvancedSettingsInline();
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
            0 => "通用",
            1 => "外观",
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

            if (sender is Control { DataContext: AddonEntry entry })
            {
                if (ViewModel != null)
                    ViewModel.SelectedAddon = entry;

                OpenAutoLaunchEditor(entry);
                e.Handled = true;
            }
        }

        private void AddonRowEditButton_OnClick(object? sender, RoutedEventArgs e)
        {
            HideAutoLaunchContextFlyout();

            if (sender is Control { DataContext: AddonEntry entry })
            {
                if (ViewModel != null)
                    ViewModel.SelectedAddon = entry;

                OpenAutoLaunchEditor(entry);
            }
        }

        private void AutoLaunchListBox_OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(AutoLaunchListBox).Properties.IsRightButtonPressed)
                return;

            if (e.Source is Visual sourceVisual)
            {
                var item = sourceVisual.FindAncestorOfType<ListBoxItem>(includeSelf: true);
                if (item != null)
                {
                    item.IsSelected = true;
                    if (item.DataContext is AddonEntry entry && ViewModel != null)
                        ViewModel.SelectedAddon = entry;
                }
            }

            if (AutoLaunchContextPopup.IsOpen)
                AutoLaunchContextPopup.IsOpen = false;

            AutoLaunchContextPopup.IsOpen = true;
            e.Handled = true;
        }

        private void HideAutoLaunchContextFlyout()
        {
            if (AutoLaunchContextPopup.IsOpen)
                AutoLaunchContextPopup.IsOpen = false;
        }

        private void AutoLaunchAddButton_OnClick(object? sender, RoutedEventArgs e)
        {
            HideAutoLaunchContextFlyout();
            OpenAutoLaunchEditor(existingEntry: null);
        }

        private void AutoLaunchContextAdd_OnClick(object? sender, RoutedEventArgs e)
        {
            HideAutoLaunchContextFlyout();
            OpenAutoLaunchEditor(existingEntry: null);
        }

        private void AutoLaunchContextEdit_OnClick(object? sender, RoutedEventArgs e)
        {
            HideAutoLaunchContextFlyout();
            if (ViewModel?.SelectedAddon is { } selected)
                OpenAutoLaunchEditor(selected);
        }

        private void AutoLaunchContextRemove_OnClick(object? sender, RoutedEventArgs e)
        {
            HideAutoLaunchContextFlyout();
            if (ViewModel?.RemoveAddonCommand.CanExecute(null) == true)
                ViewModel.RemoveAddonCommand.Execute(null);
        }

        private void OpenAutoLaunchEditor(AddonEntry? existingEntry)
        {
            CloseAutoLaunchEditor();

            GenericAddon? existingAddon = existingEntry?.Addon as GenericAddon;
            if (existingEntry != null && existingAddon == null)
                return;

            _editingAddonEntry = existingEntry;
            AutoLaunchEditorTitleText.Text = existingEntry == null ? "添加自动启动程序" : "编辑自动启动程序";

            var editorVm = new GenericAddonSetupWindowViewModel(existingAddon);
            editorVm.RequestClose += OnAutoLaunchEditorRequestClose;
            _activeAddonEditorVm = editorVm;
            AutoLaunchEditorPanel.DataContext = editorVm;

            AutoLaunchListPanel.IsVisible = false;
            AutoLaunchEditorPanel.IsVisible = true;
            UpdateSaveSettingsButtonState();
        }

        private void OnAutoLaunchEditorRequestClose(object? sender, EventArgs e)
        {
            var editorVm = _activeAddonEditorVm;
            var editingEntry = _editingAddonEntry;
            CloseAutoLaunchEditor();

            if (editorVm?.Result is not { } result || string.IsNullOrWhiteSpace(result.Path) || ViewModel == null)
                return;

            if (editingEntry == null)
            {
                var created = new AddonEntry
                {
                    IsEnabled = true,
                    Addon = result,
                };
                ViewModel.AddonList.Add(created);
                ViewModel.SelectedAddon = created;
            }
            else
            {
                var idx = ViewModel.AddonList.IndexOf(editingEntry);
                if (idx >= 0)
                {
                    var updated = new AddonEntry
                    {
                        IsEnabled = editingEntry.IsEnabled,
                        Addon = result,
                    };
                    ViewModel.AddonList[idx] = updated;
                    ViewModel.SelectedAddon = updated;
                }
            }

            ViewModel.SaveAddonListCommand.Execute(null);
        }

        private void CloseAutoLaunchEditor()
        {
            HideAutoLaunchContextFlyout();

            if (_activeAddonEditorVm != null)
            {
                _activeAddonEditorVm.RequestClose -= OnAutoLaunchEditorRequestClose;
                _activeAddonEditorVm = null;
            }

            _editingAddonEntry = null;
            AutoLaunchEditorPanel.DataContext = null;
            AutoLaunchEditorPanel.IsVisible = false;
            AutoLaunchListPanel.IsVisible = true;
            UpdateSaveSettingsButtonState();
        }

        private void OpenAdvancedSettingsInline_OnClick(object? sender, RoutedEventArgs e)
        {
            CloseAdvancedSettingsInline();

            var advVm = new AdvancedSettingsViewModel();
            advVm.RequestClose += OnAdvancedSettingsRequestClose;
            _activeAdvancedSettingsVm = advVm;
            AboutAdvancedPanel.DataContext = advVm;

            AboutMainPanel.IsVisible = false;
            AboutAdvancedPanel.IsVisible = true;
            UpdateSaveSettingsButtonState();
        }

        private void OnAdvancedSettingsRequestClose(object? sender, EventArgs e)
        {
            CloseAdvancedSettingsInline();
        }

        private void CloseAdvancedSettingsInline()
        {
            if (_activeAdvancedSettingsVm != null)
            {
                _activeAdvancedSettingsVm.RequestClose -= OnAdvancedSettingsRequestClose;
                _activeAdvancedSettingsVm = null;
            }

            AboutAdvancedPanel.DataContext = null;
            AboutAdvancedPanel.IsVisible = false;
            AboutMainPanel.IsVisible = true;
            UpdateSaveSettingsButtonState();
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

        private void I18nCta_OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;

            ViewModel?.OpenI18nCommand.Execute(null);
            e.Handled = true;
        }
    }
}
