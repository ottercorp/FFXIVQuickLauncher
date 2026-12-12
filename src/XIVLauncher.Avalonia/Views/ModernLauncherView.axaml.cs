#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using XIVLauncher.Avalonia.Controls;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    /// <summary>
    /// 现代主题启动器视图（分阶段设计：登录前右侧整列毛玻璃登录 -> 登录中原位转圈提示 -> 登录后大面积展示背景与边缘功能控件）。
    /// </summary>
    public partial class ModernLauncherView : UserControl
    {
        private enum ModernSubPage
        {
            Home = 0,
            News = 1,
            Inject = 2,
            Settings = 3,
        }

        private readonly List<ModernWallpaperItem> _wallpaperItems = ModernWallpaperItem.CreateDefaultItems();
        private readonly FrostedGlassPanel[] _glassPanels;
        private ModernSubPage _currentPage = ModernSubPage.Home;
        private MainWindowViewModel? _boundViewModel;
        private bool _wallpaperItemsBound;

        public event EventHandler<PointerPressedEventArgs>? WindowDragRequested;
        public event EventHandler? MinimizeRequested;
        public event EventHandler? MaximizeToggleRequested;
        public event EventHandler? CloseRequested;
        public event EventHandler<Control>? AccountSwitcherRequested;
        public event EventHandler? SettingsDismissed;
        public event EventHandler? CloseMainWindowGracefully;

        public ModernLauncherView()
        {
            InitializeComponent();

            _glassPanels =
            [
                LoginSidebarGlass,
                NoticeBarGlass,
                WallpaperDockGlass,
                NewsPageGlass,
                InjectPageGlass,
                SettingsModalGlass,
            ];

            foreach (var glass in _glassPanels)
            {
                glass.BackdropHost = BackgroundLayer;
            }

            DataContextChanged += OnDataContextChanged;
            ApplyActivePage(ModernSubPage.Home);
        }

        private MainWindowViewModel? Model => DataContext as MainWindowViewModel;

        /// <summary>
        /// 重新加载现代设置界面中的配置项。
        /// </summary>
        public void ReloadSettings()
        {
            ModernSettings.ReloadSettings();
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
            MaxIconPath.Data = StreamGeometry.Parse(isMaximized
                ? "M21.5 19.4375H19.4375V21.5H10.5V12.5625H12.5625V10.5H21.5V19.4375ZM11.4629 20.5371H18.4746V13.5254H11.4629V20.5371ZM13.5254 12.5625H19.4375V18.4746H20.5371V11.4629H13.5254V12.5625Z"
                : "M21 21H11V11H21V21ZM12 20H20V12H12V20Z");
        }

        /// <summary>
        /// 释放当前绑定的现代壁纸图像并清理缓存（切回传统模式或窗口关闭时调用）。
        /// </summary>
        public void ReleaseWallpaperVisuals()
        {
            WallpaperImage.Source = null;
            SubPageBlurredWallpaper.Source = null;
            WallpaperPreviewImage.Source = null;
            WallpaperPreviewPopup.IsVisible = false;

            if (_wallpaperItemsBound)
            {
                WallpaperItemsControl.ItemsSource = null;
                _wallpaperItemsBound = false;
            }

            foreach (var glass in _glassPanels)
            {
                glass.BackdropImage = null;
            }

            ModernWallpaperItem.ClearCaches();
        }

        /// <summary>
        /// 根据当前深浅色和壁纸编号同步高清壁纸、高斯模糊底层、全部语义化色彩资源与毛玻璃面板材质。
        /// </summary>
        public void RefreshThemeVisuals()
        {
            // 传统模式下不解码现代壁纸与高斯模糊底层，避免启动时额外 CPU/内存开销
            if (Model?.IsModernUi != true)
                return;

            var isDark = Model.IsModernDarkTheme;
            var wallpaperIndex = Model.ModernWallpaperIndex;

            foreach (var item in _wallpaperItems)
            {
                item.IsDarkTheme = isDark;
                item.IsSelected = item.Index == wallpaperIndex;
            }

            var fullWallpaper = ModernWallpaperItem.LoadFullWallpaper(wallpaperIndex, isDark);
            var blurredWallpaper = ModernWallpaperItem.LoadBlurredWallpaper(wallpaperIndex, isDark);

            WallpaperImage.Source = fullWallpaper;
            SubPageBlurredWallpaper.Source = blurredWallpaper;

            ApplyModernPaletteResources(isDark);

            ModernRootBorder.Background = new SolidColorBrush(isDark ? Color.Parse("#FF0E0E0E") : Color.Parse("#FFFFFFFF"));
            // 顶部标题栏采用自上而下柔和渐变，与底层壁纸自然衔接，避免纯色生硬分界
            TitleBarRegion.Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = isDark
                    ?
                    [
                        new GradientStop(Color.Parse("#8008080C"), 0.0),
                        new GradientStop(Color.Parse("#2E08080C"), 0.6),
                        new GradientStop(Color.Parse("#0008080C"), 1.0),
                    ]
                    :
                    [
                        new GradientStop(Color.Parse("#88FFFFFF"), 0.0),
                        new GradientStop(Color.Parse("#36FFFFFF"), 0.6),
                        new GradientStop(Color.Parse("#00FFFFFF"), 1.0),
                    ]
            };

            var utilIconBrush = new SolidColorBrush(isDark ? Color.Parse("#FFB4B4BE") : Color.Parse("#FF52525E"));
            BackIconPath.Fill = utilIconBrush;
            RefreshIconPath.Fill = utilIconBrush;
            SettingsTitleIconPath.Fill = utilIconBrush;
            MiniIconBar.Background = utilIconBrush;
            MaxIconPath.Fill = utilIconBrush;

            // 为每个毛玻璃面板注入像素对齐的高斯模糊底图及对应浓度的玻璃着色层
            foreach (var glass in _glassPanels)
            {
                glass.BackdropImage = blurredWallpaper;
                glass.IsDarkTheme = isDark;
                glass.BorderBrush = new SolidColorBrush(isDark ? Color.Parse("#30FFFFFF") : Color.Parse("#24000000"));
            }

            // 右侧整列登录毛玻璃（参考图 1：沉稳高质感半透明磨砂，确保登录控件与 Logo 清晰醒目）
            LoginSidebarGlass.TintBrush = new SolidColorBrush(isDark ? Color.Parse("#B80A0A10") : Color.Parse("#CCF2F3F7"));
            // 公告条保留半透明磨砂底色且不绘制边框
            NoticeBarGlass.BorderBrush = Brushes.Transparent;
            NoticeBarGlass.TintBrush = new SolidColorBrush(isDark ? Color.Parse("#780C0C12") : Color.Parse("#9CEEEFF4"));
            // 壁纸药丸高对比（参考图 2 底部居中圆形按钮）
            WallpaperDockGlass.TintBrush = new SolidColorBrush(isDark ? Color.Parse("#B8101016") : Color.Parse("#CCFFFFFF"));
            // 二级大弹窗略提高不透明度以保证长文、进程列表与设置表单可读性
            NewsPageGlass.TintBrush = new SolidColorBrush(isDark ? Color.Parse("#D616161C") : Color.Parse("#E0F4F5F8"));
            InjectPageGlass.TintBrush = new SolidColorBrush(isDark ? Color.Parse("#D616161C") : Color.Parse("#E0F4F5F8"));
            SettingsModalGlass.TintBrush = new SolidColorBrush(isDark ? Color.Parse("#DE18181F") : Color.Parse("#E6F4F5F8"));

            SubPageBackdropOverlay.Background = new SolidColorBrush(isDark ? Color.Parse("#A808080C") : Color.Parse("#B8F4F5F8"));
            UpdateSubPageBackdrop();
        }

        private void ApplyModernPaletteResources(bool isDark)
        {
            if (isDark)
            {
                SetResourceBrush("ModernTextPrimaryBrush", "#FFFFFFFF");
                SetResourceBrush("ModernTextSecondaryBrush", "#FFD2D2DC");
                SetResourceBrush("ModernTextMutedBrush", "#FF9090A0");
                SetResourceBrush("ModernInputBgBrush", "#AD111117");
                SetResourceBrush("ModernInputHoverBgBrush", "#C9181821");
                SetResourceBrush("ModernInputFocusBgBrush", "#E014141C");
                SetResourceBrush("ModernInputBorderBrush", "#33FFFFFF");
                SetResourceBrush("ModernInputHoverBorderBrush", "#59FFFFFF");
                SetResourceBrush("ModernPopupBgBrush", "#F5181820");
                SetResourceBrush("ModernPopupBorderBrush", "#36FFFFFF");
                SetResourceBrush("ModernSidebarBgBrush", "#BA121218");
                SetResourceBrush("ModernHoverBgBrush", "#1CFFFFFF");
                SetResourceBrush("ModernSelectedBgBrush", "#337C4BFF");
                SetResourceBrush("ModernSecondaryBtnBgBrush", "#1FFFFFFF");
                SetResourceBrush("ModernSecondaryBtnHoverBgBrush", "#30FFFFFF");
                SetResourceBrush("ModernSeparatorBrush", "#20FFFFFF");
                SetResourceBrush("ModernScrollThumbBrush", "#4DFFFFFF");
                SetResourceBrush("ModernToggleOffBrush", "#FF2D2D36");
                SetResourceBrush("ModernToggleKnobOffBrush", "#FF9E9EA8");
            }
            else
            {
                SetResourceBrush("ModernTextPrimaryBrush", "#FF141418");
                SetResourceBrush("ModernTextSecondaryBrush", "#FF464652");
                SetResourceBrush("ModernTextMutedBrush", "#FF6E6E7C");
                SetResourceBrush("ModernInputBgBrush", "#D6FFFFFF");
                SetResourceBrush("ModernInputHoverBgBrush", "#EBFFFFFF");
                SetResourceBrush("ModernInputFocusBgBrush", "#FFFFFFFF");
                SetResourceBrush("ModernInputBorderBrush", "#29000000");
                SetResourceBrush("ModernInputHoverBorderBrush", "#4D000000");
                SetResourceBrush("ModernPopupBgBrush", "#FAFFFFFF");
                SetResourceBrush("ModernPopupBorderBrush", "#24000000");
                SetResourceBrush("ModernSidebarBgBrush", "#CCFFFFFF");
                SetResourceBrush("ModernHoverBgBrush", "#14000000");
                SetResourceBrush("ModernSelectedBgBrush", "#217C4BFF");
                SetResourceBrush("ModernSecondaryBtnBgBrush", "#14000000");
                SetResourceBrush("ModernSecondaryBtnHoverBgBrush", "#22000000");
                SetResourceBrush("ModernSeparatorBrush", "#1C000000");
                SetResourceBrush("ModernScrollThumbBrush", "#40000000");
                SetResourceBrush("ModernToggleOffBrush", "#FFD0D0DA");
                SetResourceBrush("ModernToggleKnobOffBrush", "#FFFFFFFF");
            }
        }

        private void SetResourceBrush(string key, string hexColor)
        {
            var color = Color.Parse(hexColor);
            if (Resources.TryGetValue(key, out var existing) && existing is SolidColorBrush mutableBrush)
            {
                mutableBrush.Color = color;
            }
            else
            {
                Resources[key] = new SolidColorBrush(color);
            }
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
            if (e.PropertyName == nameof(MainWindowViewModel.IsModernUi))
            {
                if (Model?.IsModernUi == true)
                    RefreshThemeVisuals();
                else
                    ReleaseWallpaperVisuals();
            }
            else if (e.PropertyName is nameof(MainWindowViewModel.ModernThemeMode)
                or nameof(MainWindowViewModel.ModernWallpaperIndex)
                or nameof(MainWindowViewModel.IsModernDarkTheme))
            {
                RefreshThemeVisuals();
            }
            else if (e.PropertyName == nameof(MainWindowViewModel.IsModernLoggedIn))
            {
                // 登录成功或切换账号返回登录页时，重置二级视图并重绘毛玻璃对齐坐标
                ApplyActivePage(ModernSubPage.Home);
                InvalidateAllGlassPanels();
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

        private void InvalidateAllGlassPanels()
        {
            foreach (var glass in _glassPanels)
            {
                glass.InvalidateVisual();
            }
        }

        private void ApplyActivePage(ModernSubPage page)
        {
            // 离开登录后大厅的注入器页面时，停止后台游戏进程轮询
            if (_currentPage == ModernSubPage.Inject && page != ModernSubPage.Inject && Model?.IsInjectMode == true)
            {
                Model.SwitchCard(MainWindowViewModel.LoginCard.MainPage);
            }

            _currentPage = page;
            LoginContentPanel.IsVisible = page != ModernSubPage.Settings;
            LobbyHeaderBar.IsVisible = page != ModernSubPage.Settings;
            HomePagePanel.IsVisible = page == ModernSubPage.Home;
            NewsPagePanel.IsVisible = page == ModernSubPage.News;
            InjectPagePanel.IsVisible = page == ModernSubPage.Inject;
            SettingsModalPanel.IsVisible = page == ModernSubPage.Settings;

            UpdateSubPageBackdrop();
            UpdateNavIndicators();
        }

        private void UpdateSubPageBackdrop()
        {
            var isSubPage = _currentPage != ModernSubPage.Home;
            SubPageBlurredWallpaper.IsVisible = isSubPage;
            SubPageBackdropOverlay.IsVisible = isSubPage;
            BackNavButton.Opacity = isSubPage ? 1.0 : 0.4;
        }

        private void UpdateNavIndicators()
        {
            HomeNavButton.Classes.Set("active", _currentPage == ModernSubPage.Home);
            NewsNavButton.Classes.Set("active", _currentPage == ModernSubPage.News);
            InjectNavButton.Classes.Set("active", _currentPage == ModernSubPage.Inject);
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
            ApplyActivePage(ModernSubPage.Home);
        }

        private void NewsNavButton_OnClick(object? sender, RoutedEventArgs e)
        {
            ApplyActivePage(ModernSubPage.News);
        }

        private void InjectNavButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (_currentPage == ModernSubPage.Inject)
            {
                ApplyActivePage(ModernSubPage.Home);
                return;
            }

            ApplyActivePage(ModernSubPage.Inject);
            Model?.SwitchCard(MainWindowViewModel.LoginCard.InjectMode);
        }

        private void SettingsNavButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (_currentPage == ModernSubPage.Settings)
            {
                ApplyActivePage(ModernSubPage.Home);
                return;
            }

            ModernSettings.ReloadSettings();
            ApplyActivePage(ModernSubPage.Settings);
        }

        private void ModernSettings_OnSettingsDismissed(object? sender, EventArgs e)
        {
            ApplyActivePage(ModernSubPage.Home);
            SettingsDismissed?.Invoke(this, EventArgs.Empty);
        }

        private void ModernSettings_OnCloseRequested(object? sender, EventArgs e)
        {
            ApplyActivePage(ModernSubPage.Home);
        }

        private void ModernSettings_OnCloseMainWindowGracefully(object? sender, EventArgs e)
        {
            CloseMainWindowGracefully?.Invoke(this, EventArgs.Empty);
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
            if (Model?.CanSwitchAccount != true)
                return;

            var anchor = sender as Control
                         ?? (Model.IsModernLoggedIn ? ModernAccountSwitcherButton : LoginAccountSwitcherButton);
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

        private void WallpaperDock_OnPointerEntered(object? sender, PointerEventArgs e)
        {
            if (!_wallpaperItemsBound)
            {
                WallpaperItemsControl.ItemsSource = _wallpaperItems;
                _wallpaperItemsBound = true;
            }

            WallpaperDockCollapsedIcon.IsVisible = false;
            WallpaperItemsControl.IsVisible = true;
            WallpaperDockGlass.InvalidateVisual();
        }

        private void WallpaperDock_OnPointerExited(object? sender, PointerEventArgs e)
        {
            WallpaperItemsControl.IsVisible = false;
            WallpaperDockCollapsedIcon.IsVisible = true;
            WallpaperPreviewPopup.IsVisible = false;
            WallpaperPreviewImage.Source = null;
            WallpaperDockGlass.InvalidateVisual();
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
            WallpaperPreviewImage.Source = null;
        }
    }
}
