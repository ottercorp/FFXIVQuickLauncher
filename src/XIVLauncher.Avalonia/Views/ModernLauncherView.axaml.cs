#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Material.Icons;
using XIVLauncher.Common.Game;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    /// <summary>
    /// 现代主题启动器视图（像素级复刻 2026 韩服官方新启动器，并融合一屏登录与 24 张官方壁纸切换）。
    /// </summary>
    public partial class ModernLauncherView : UserControl
    {
        private enum ModernSubPage
        {
            Home = 0,
            News = 1,
            Settings = 2,
        }

        private readonly List<ModernWallpaperItem> _wallpaperItems = ModernWallpaperItem.CreateDefaultItems();
        private ModernSubPage _currentPage = ModernSubPage.Home;
        private MainWindowViewModel? _boundViewModel;

        public event EventHandler<PointerPressedEventArgs>? WindowDragRequested;
        public event EventHandler? MinimizeRequested;
        public event EventHandler? MaximizeToggleRequested;
        public event EventHandler? CloseRequested;
        public event EventHandler<Control>? AccountSwitcherRequested;
        public event EventHandler? OpenSettingsRequested;

        public ModernLauncherView()
        {
            InitializeComponent();
            WallpaperItemsControl.ItemsSource = _wallpaperItems;

            DataContextChanged += OnDataContextChanged;
            ApplyActivePage(ModernSubPage.Home);
        }

        private MainWindowViewModel? Model => DataContext as MainWindowViewModel;

        /// <summary>
        /// 将共享的 SettingsControl 挂载到现代主题设置弹窗中。
        /// </summary>
        public void AttachSettingsControl(Control? settingsControl)
        {
            ModernSettingsHost.Content = settingsControl;
        }

        /// <summary>
        /// 打开现代主题内嵌设置弹窗。
        /// </summary>
        public void ShowSettingsModal()
        {
            ApplyActivePage(ModernSubPage.Settings);
        }

        /// <summary>
        /// 返回现代主题主页。
        /// </summary>
        public void ShowHomePage()
        {
            ApplyActivePage(ModernSubPage.Home);
        }

        /// <summary>
        /// 同步当前窗口最大化状态对应的按钮图标。
        /// </summary>
        public void UpdateMaximizeIcon(bool isMaximized)
        {
            // 精确复刻原版 .btn_max 与 .btn_max.on 的 SVG 路径
            MaxIconPath.Data = StreamGeometry.Parse(isMaximized
                ? "M21.5 19.4375H19.4375V21.5H10.5V12.5625H12.5625V10.5H21.5V19.4375ZM11.4629 20.5371H18.4746V13.5254H11.4629V20.5371ZM13.5254 12.5625H19.4375V18.4746H20.5371V11.4629H13.5254V12.5625Z"
                : "M21 21H11V11H21V21ZM12 20H20V12H12V20Z");
        }

        /// <summary>
        /// 根据当前设置刷新背景壁纸、深浅色配色与所有表面质感。
        /// </summary>
        public void RefreshThemeVisuals()
        {
            var isDark = Model?.IsModernDarkTheme ?? true;
            var wallpaperIndex = Model?.ModernWallpaperIndex ?? 11;

            foreach (var item in _wallpaperItems)
            {
                item.IsDarkTheme = isDark;
                item.IsSelected = item.Index == wallpaperIndex;
            }

            WallpaperImage.Source = ModernWallpaperItem.LoadFullWallpaper(wallpaperIndex, isDark);

            // 同步明暗主题关键表面颜色（精确对照 ui.css 的 light-dark 变量）
            ModernRootBorder.Background = Brush.Parse(isDark ? "#FF0E0E0E" : "#FFFFFFFF");
            TitleBarRegion.Background = Brush.Parse(isDark ? "#4D000000" : "#4DFFFFFF");
            TitleBarLabel.Foreground = Brush.Parse(isDark ? "#88FFFFFF" : "#88222222");

            var utilIconBrush = Brush.Parse(isDark ? "#FF999999" : "#FF666666");
            BackIconPath.Fill = utilIconBrush;
            RefreshIconPath.Fill = utilIconBrush;
            MiniIconPath.Fill = utilIconBrush;
            MaxIconPath.Fill = utilIconBrush;
            CloseIconPath.Fill = utilIconBrush;
            ThemeToggleIcon.Foreground = utilIconBrush;
            ThemeToggleIcon.Kind = isDark ? MaterialIconKind.WeatherSunny : MaterialIconKind.WeatherNight;

            HomeIconPath.Fill = Brush.Parse(isDark ? "#FFFFFFFF" : "#FF222222");
            SettingsGearIconPath.Fill = Brush.Parse(isDark ? "#FF999999" : "#FF444444");

            NoticeBarBorder.Background = Brush.Parse(isDark ? "#1CFFFFFF" : "#80FFFFFF");
            NoticeBarBorder.BorderBrush = Brush.Parse(isDark ? "#26FFFFFF" : "#22000000");
            NoticeTitleText.Foreground = Brush.Parse(isDark ? "#FFFFFFFF" : "#FF222222");
            var noticeArrowBrush = Brush.Parse(isDark ? "#FFAAAAAA" : "#FF555555");
            NoticePrevIcon.Fill = noticeArrowBrush;
            NoticeNextIcon.Fill = noticeArrowBrush;

            LoginCardBorder.Background = Brush.Parse(isDark ? "#CC0A0A0D" : "#D9F4F4F8");
            LoginCardBorder.BorderBrush = Brush.Parse(isDark ? "#2EFFFFFF" : "#24000000");
            LoginCardHeaderText.Foreground = Brush.Parse(isDark ? "#FFFFFFFF" : "#FF1A1A1E");

            WallpaperDockBorder.Background = Brush.Parse(isDark ? "#E8111111" : "#F2FFFFFF");
            WallpaperDockBorder.BorderBrush = Brush.Parse(isDark ? "#FF333333" : "#FFDDDDDD");
            WallpaperDockCollapsedIcon.Foreground = Brush.Parse(isDark ? "#FFCCCCCC" : "#FF444444");
            WallpaperPreviewPopup.BorderBrush = Brush.Parse(isDark ? "#FF333333" : "#FFDDDDDD");

            NewsPagePanel.Background = Brush.Parse(isDark ? "#EB18181D" : "#F0F6F6F9");
            NewsPagePanel.BorderBrush = Brush.Parse(isDark ? "#2EFFFFFF" : "#24000000");
            NewsPageHeading.Foreground = Brush.Parse(isDark ? "#FFFFFFFF" : "#FF1A1A1E");
            NewsPageBannerHeading.Foreground = Brush.Parse(isDark ? "#FFFFFFFF" : "#FF1A1A1E");

            SubPageBackdropOverlay.Background = Brush.Parse(isDark ? "#BD000000" : "#BFFFFFFF");
            UpdateSubPageBackdrop();
        }

        private void OnDataContextChanged(object? sender, EventArgs e)
        {
            if (_boundViewModel != null)
            {
                _boundViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            }

            _boundViewModel = DataContext as MainWindowViewModel;

            if (_boundViewModel != null)
            {
                _boundViewModel.PropertyChanged += OnViewModelPropertyChanged;
            }

            RefreshThemeVisuals();
            UpdateNavIndicators();
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(MainWindowViewModel.ModernThemeMode)
                or nameof(MainWindowViewModel.ModernWallpaperIndex)
                or nameof(MainWindowViewModel.IsModernDarkTheme))
            {
                RefreshThemeVisuals();
            }
            else if (e.PropertyName == nameof(MainWindowViewModel.IsInjectMode))
            {
                UpdateNavIndicators();
            }
            else if (e.PropertyName == nameof(MainWindowViewModel.LoginCardTransitionerIndex) && Model != null)
            {
                if (ModernLoginCardCarousel.SelectedIndex != Model.LoginCardTransitionerIndex)
                    ModernLoginCardCarousel.SelectedIndex = Model.LoginCardTransitionerIndex;
            }
        }

        private void ApplyActivePage(ModernSubPage page)
        {
            _currentPage = page;
            HomePagePanel.IsVisible = page == ModernSubPage.Home;
            NewsPagePanel.IsVisible = page == ModernSubPage.News;
            SettingsModalPanel.IsVisible = page == ModernSubPage.Settings;

            UpdateSubPageBackdrop();
            UpdateNavIndicators();
        }

        private void UpdateSubPageBackdrop()
        {
            var isSubPage = _currentPage != ModernSubPage.Home;
            SubPageBackdropOverlay.IsVisible = isSubPage;
            WallpaperImage.Effect = isSubPage ? new BlurEffect { Radius = 24 } : null;
            BackNavButton.Opacity = isSubPage ? 1.0 : 0.4;
        }

        private void UpdateNavIndicators()
        {
            var isInject = Model?.IsInjectMode == true && _currentPage == ModernSubPage.Home;
            HomeNavButton.Classes.Set("active", _currentPage == ModernSubPage.Home && !isInject);
            NewsNavButton.Classes.Set("active", _currentPage == ModernSubPage.News);
            InjectNavButton.Classes.Set("active", isInject);
        }

        private void TitleBar_OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;

            if (e.ClickCount == 2)
            {
                MaximizeToggleRequested?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                return;
            }

            WindowDragRequested?.Invoke(this, e);
        }

        private void BackNavButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (_currentPage != ModernSubPage.Home)
                ApplyActivePage(ModernSubPage.Home);
        }

        private void HomeNavButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (Model?.IsInjectMode == true)
                Model.BackToLoginCommand.Execute(null);

            ApplyActivePage(ModernSubPage.Home);
        }

        private void NewsNavButton_OnClick(object? sender, RoutedEventArgs e)
        {
            ApplyActivePage(ModernSubPage.News);
        }

        private void InjectNavButton_OnClick(object? sender, RoutedEventArgs e)
        {
            ApplyActivePage(ModernSubPage.Home);
            Model?.InjectModeSwitchCommand.Execute(null);
            UpdateNavIndicators();
        }

        private void SettingsNavButton_OnClick(object? sender, RoutedEventArgs e)
        {
            OpenSettingsRequested?.Invoke(this, EventArgs.Empty);
            ApplyActivePage(ModernSubPage.Settings);
        }

        private void MinimizeButton_OnClick(object? sender, RoutedEventArgs e)
        {
            MinimizeRequested?.Invoke(this, EventArgs.Empty);
        }

        private void MaximizeButton_OnClick(object? sender, RoutedEventArgs e)
        {
            MaximizeToggleRequested?.Invoke(this, EventArgs.Empty);
        }

        private void CloseButton_OnClick(object? sender, RoutedEventArgs e)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        private void AccountSwitcherButton_OnClick(object? sender, RoutedEventArgs e)
        {
            var anchor = sender as Control ?? ModernAccountSwitcherButton;
            AccountSwitcherRequested?.Invoke(this, anchor);
        }

        private void BannerImage_OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(sender as Visual).Properties.IsLeftButtonPressed)
                return;

            if (Model?.News.OpenBannerCommand.CanExecute(null) == true)
            {
                Model.News.OpenBannerCommand.Execute(null);
                e.Handled = true;
            }
        }

        private void ModernNewsListBox_OnTapped(object? sender, TappedEventArgs e)
        {
            var itemContainer = FindAncestor<ListBoxItem>(e.Source as Visual);
            if (itemContainer?.DataContext is not News newsItem)
                return;

            if (Model?.News.OpenNewsCommand.CanExecute(newsItem) == true)
            {
                Model.News.OpenNewsCommand.Execute(newsItem);
            }
        }

        private void WallpaperDock_OnPointerEntered(object? sender, PointerEventArgs e)
        {
            WallpaperDockCollapsedIcon.IsVisible = false;
            WallpaperItemsControl.IsVisible = true;
        }

        private void WallpaperDock_OnPointerExited(object? sender, PointerEventArgs e)
        {
            WallpaperItemsControl.IsVisible = false;
            WallpaperDockCollapsedIcon.IsVisible = true;
            WallpaperPreviewPopup.IsVisible = false;
        }

        private void WallpaperItemButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: int index })
            {
                Model?.SelectModernWallpaper(index);
            }
        }

        private void WallpaperItemButton_OnPointerEntered(object? sender, PointerEventArgs e)
        {
            if (sender is Button { DataContext: ModernWallpaperItem item })
            {
                WallpaperPreviewImage.Source = item.PreviewBitmap;
                WallpaperPreviewName.Text = item.DisplayName;
                WallpaperPreviewPopup.IsVisible = true;
            }
        }

        private void WallpaperItemButton_OnPointerExited(object? sender, PointerEventArgs e)
        {
            WallpaperPreviewPopup.IsVisible = false;
        }

        private static T? FindAncestor<T>(Visual? current) where T : Visual
        {
            while (current != null)
            {
                if (current is T match)
                    return match;

                current = current.GetVisualParent();
            }

            return null;
        }
    }
}
