#nullable enable

using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;
using XIVLauncher.Avalonia.Controls;
using XIVLauncher.Avalonia.Converters;
using XIVLauncher.Avalonia.Motion;
using XIVLauncher.Settings;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    /// <summary>
    /// 现代主题启动器视图（分阶段设计：登录前右侧整列毛玻璃登录 -> 登录中原位转圈提示 -> 登录后大面积展示背景与边缘功能控件）。
    /// 全视图状态变化统一接入 ModernMotion：方向明确、全程可打断、尊重系统“减少动态效果”。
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

        private const double WallpaperIntroStartScale = 1.1;
        private const double WallpaperIntroTargetScale = 1.0;
        private const double PlayFlowCycleWidth = 300.0;
        private const double PlayFlowUpperPeriodSeconds = 6.0;
        private const double PlayFlowLowerPeriodSeconds = 9.5;
        private const double PlayFlowLowerPhaseOffsetSeconds = 2.8;
        private static readonly TimeSpan WallpaperIntroFadeDuration = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan WallpaperIntroDuration = TimeSpan.FromSeconds(10);

        private readonly FrostedGlassPanel[] _glassPanels;
        private ModernSubPage _currentPage = ModernSubPage.Home;
        private MainWindowViewModel? _boundViewModel;
        private NewsViewModel? _boundNewsViewModel;
        private ModernActivitiesViewModel? _boundActivitiesViewModel;
        private Window? _hookedWindow;

        private bool _hasAppliedInitialStage;
        private bool _hasAppliedInitialWallpaper;
        private bool _isWallpaperIntroPending = true;
        private bool _isWallpaperIntroRunning;
        private bool? _lastMaximizedState;
        private string _lastNoticeTitle = string.Empty;
        private bool _isNoticeListExpanded;
        private bool _isUpdatingNoticeMenuState;
        private ModernNoticePosition _noticePosition = ModernNoticePosition.TopLeft;
        private string _lastBannerTitle = string.Empty;
        private Bitmap? _currentBannerBitmap;
        private readonly DispatcherTimer _activitiesCloseTimer;
        private bool _activitiesPinnedByClick;
        private long _activitiesOpenedByHoverTicks;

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
            ApplyPlatformChrome();
            ApplyWindowsChromeRoles();

            _glassPanels =
            [
                LoginSidebarGlass,
                NoticeBarGlass,
                NoticeListGlass,
                NoticeExpandGlass,
                NewsPageGlass,
                InjectPageGlass,
                SettingsModalGlass,
                ActivitiesDropdownGlass,
                LaunchOptionsMenuGlass,
                NoticeMenuGlass,
            ];

            foreach (var glass in _glassPanels)
            {
                glass.BackdropHost = BackgroundLayer;
            }

            DataContextChanged += OnDataContextChanged;
            AttachedToVisualTree += OnAttachedToVisualTree;
            DetachedFromVisualTree += OnDetachedFromVisualTree;

            _activitiesCloseTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(180),
            };
            _activitiesCloseTimer.Tick += ActivitiesCloseTimer_OnTick;

            ModernRootBorder.AddHandler(PointerPressedEvent, OnRootPointerPressedTunnel, RoutingStrategies.Tunnel);
            ModernRootBorder.AddHandler(KeyDownEvent, OnRootKeyDownTunnel, RoutingStrategies.Tunnel);

            SyncReducedMotionClass(ModernMotion.IsReducedMotion);
            ApplyActivePage(ModernSubPage.Home, animate: false);
        }

        private MainWindowViewModel? Model => DataContext as MainWindowViewModel;

        private void ApplyPlatformChrome()
        {
            if (!OperatingSystem.IsMacOS())
                return;

            // macOS 使用左上角原生红黄绿交通灯；隐藏自绘的 Windows 风格窗口按钮并为其预留位置
            // 保持原来的 42px 顶栏高度与 5/12 边距；交通灯由原生布局移到 (12, 14)，右侧留 12px 间隔
            WindowCaptionButtons.IsVisible = false;
            TitleBarRegion.Padding = new Thickness(84, 5, 12, 5);
        }

        private void ApplyWindowsChromeRoles()
        {
            if (!OperatingSystem.IsWindows())
                return;

            WindowDecorationProperties.SetElementRole(TitleBarRegion, WindowDecorationsElementRole.TitleBar);
            WindowDecorationProperties.SetElementRole(LobbyHeaderDragArea, WindowDecorationsElementRole.TitleBar);
            WindowDecorationProperties.SetElementRole(TitleBarPreparingPanel, WindowDecorationsElementRole.User);
            WindowDecorationProperties.SetElementRole(BackNavButton, WindowDecorationsElementRole.User);
            WindowDecorationProperties.SetElementRole(RefreshContentButton, WindowDecorationsElementRole.User);
            WindowDecorationProperties.SetElementRole(TitleInjectButton, WindowDecorationsElementRole.User);
            WindowDecorationProperties.SetElementRole(TitleWorldStatusButton, WindowDecorationsElementRole.User);
            WindowDecorationProperties.SetElementRole(TitleSettingsButton, WindowDecorationsElementRole.User);
            WindowDecorationProperties.SetElementRole(ActivitiesNavButton, WindowDecorationsElementRole.User);
            WindowDecorationProperties.SetElementRole(RechargeNavButton, WindowDecorationsElementRole.User);
            WindowDecorationProperties.SetElementRole(ItemShopNavButton, WindowDecorationsElementRole.User);
            WindowDecorationProperties.SetElementRole(RisingStonesNavButton, WindowDecorationsElementRole.User);
            WindowDecorationProperties.SetElementRole(TitleMinimizeButton, WindowDecorationsElementRole.MinimizeButton);
            WindowDecorationProperties.SetElementRole(TitleMaximizeButton, WindowDecorationsElementRole.MaximizeButton);
            WindowDecorationProperties.SetElementRole(TitleCloseButton, WindowDecorationsElementRole.CloseButton);
        }

        private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            ModernMotion.ReducedMotionChanged += OnReducedMotionChanged;
            SyncReducedMotionClass(ModernMotion.RefreshSystemReducedMotion());

            if (TopLevel.GetTopLevel(this) is Window window && !ReferenceEquals(_hookedWindow, window))
            {
                if (_hookedWindow != null)
                {
                    _hookedWindow.Activated -= OnHostWindowActivated;
                    _hookedWindow.Deactivated -= OnHostWindowDeactivated;
                    _hookedWindow.PositionChanged -= OnHostWindowPositionChanged;
                    _hookedWindow.PropertyChanged -= OnHostWindowPropertyChanged;
                }

                _hookedWindow = window;
                _hookedWindow.Activated += OnHostWindowActivated;
                _hookedWindow.Deactivated += OnHostWindowDeactivated;
                _hookedWindow.PositionChanged += OnHostWindowPositionChanged;
                _hookedWindow.PropertyChanged += OnHostWindowPropertyChanged;
            }

            SyncContinuousAnimations();
            // 子控件在 AttachedToVisualTree 当下可能尚未挂入可视树，延后到渲染调度再校验并启动
            Dispatcher.UIThread.Post(() =>
            {
                SyncContinuousAnimations();
                TryStartWallpaperIntro();
            }, DispatcherPriority.Render);
        }

        private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            ModernMotion.ReducedMotionChanged -= OnReducedMotionChanged;
            if (_hookedWindow != null)
            {
                _hookedWindow.Activated -= OnHostWindowActivated;
                _hookedWindow.Deactivated -= OnHostWindowDeactivated;
                _hookedWindow.PositionChanged -= OnHostWindowPositionChanged;
                _hookedWindow.PropertyChanged -= OnHostWindowPropertyChanged;
                _hookedWindow = null;
            }

            CloseActivitiesPopup();
            ModernMotion.SetSpinning(RefreshIconPath, isSpinning: false, immediate: true);
            ModernMotion.SetSpinning(ActivitiesRefreshIcon, isSpinning: false, immediate: true);
            ModernMotion.SetPulseOpacity(PlayAuroraGlow, active: false, minOpacity: 0.45, maxOpacity: 0.85, restoreOpacity: 0.55, immediate: true);
            LoginProgressSpinner.IsActive = false;
            LaunchProgressSpinner.IsActive = false;
            ModernMotion.SetLoopingFlow(PlayFlowUpperLayer, active: false, PlayFlowCycleWidth, PlayFlowUpperPeriodSeconds);
            ModernMotion.SetLoopingFlow(
                PlayFlowLowerLayer,
                active: false,
                PlayFlowCycleWidth,
                PlayFlowLowerPeriodSeconds,
                PlayFlowLowerPhaseOffsetSeconds);
            PlayFlowUpperLayer.Opacity = 0.0;
            PlayFlowLowerLayer.Opacity = 0.0;
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);

            // 切回传统模式或视图显隐变化时同步暂停/恢复持续性后台动效
            if (change.Property == IsVisibleProperty)
            {
                var isVisible = change.GetNewValue<bool>();
                if (!isVisible)
                    CloseActivitiesPopup();
                SyncContinuousAnimations(immediateStop: !isVisible);
            }
        }

        private void OnHostWindowActivated(object? sender, EventArgs e)
        {
            // 用户在系统设置中切换“视觉效果 -> 动画效果”并切回窗口时即时生效
            SyncReducedMotionClass(ModernMotion.RefreshSystemReducedMotion());
        }

        private void OnHostWindowDeactivated(object? sender, EventArgs e)
        {
            CloseActivitiesPopup();
        }

        private void OnHostWindowPositionChanged(object? sender, PixelPointEventArgs e)
        {
            foreach (var glass in _glassPanels)
                glass.InvalidateIfGeometryChanged();
        }

        private void OnHostWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            // 启动游戏后主窗口 Hide() 不会触发 DetachedFromVisualTree，需随窗口显隐/最小化及时暂停或恢复循环动效
            if (e.Property == Window.IsVisibleProperty || e.Property == Window.WindowStateProperty)
            {
                SyncContinuousAnimations(immediateStop: !CanRunContinuousAnimations());
                TryStartWallpaperIntro();
            }
        }

        private void OnReducedMotionChanged(object? sender, bool isReduced)
        {
            if (isReduced && _isWallpaperIntroRunning)
            {
                _isWallpaperIntroRunning = false;
                ModernMotion.ResetVisualState(WallpaperFadeLayer, opacity: 1.0);
                ModernMotion.ResetVisualState(WallpaperZoomLayer, opacity: 1.0);
            }

            SyncReducedMotionClass(isReduced);
        }

        private void SyncReducedMotionClass(bool isReduced)
        {
            ModernRootBorder.Classes.Set("modern-reduced-motion", isReduced);
            SyncContinuousAnimations(immediateStop: isReduced);
        }

        private bool CanRunContinuousAnimations()
        {
            return IsVisible && !ModernMotion.IsReducedMotion && ModernMotion.IsVisualHostVisible(this);
        }

        /// <summary>
        /// 按宿主窗口可见性与当前业务状态统一同步所有持续循环动效，避免窗口隐藏或最小化期间空跑帧回调。
        /// </summary>
        private void SyncContinuousAnimations(bool immediateStop = false)
        {
            var canAnimate = CanRunContinuousAnimations();
            var shouldPulse = canAnimate && Model?.IsLaunchingGame == true;
            var shouldSpin = canAnimate && Model?.IsRefreshingContent == true;
            var shouldSpinActivitiesRefresh = canAnimate && !immediateStop
                && ActivitiesPopup.IsOpen
                && Model?.Activities.IsLoading == true;
            var shouldSpinLogin = canAnimate && !immediateStop
                && Model?.IsModernLoggedIn != true
                && Model?.LoginCardTransitionerIndex == (int)MainWindowViewModel.LoginCard.Logining;
            var shouldSpinLaunch = canAnimate && !immediateStop
                && Model?.IsModernLoggedIn == true
                && Model?.IsLaunchingGame == true;

            ModernMotion.SetPulseOpacity(
                PlayAuroraGlow,
                active: shouldPulse,
                minOpacity: 0.45,
                maxOpacity: 0.85,
                periodSeconds: 1.5,
                restoreOpacity: 0.55,
                immediate: immediateStop || !canAnimate);

            ModernMotion.SetSpinning(
                RefreshIconPath,
                isSpinning: shouldSpin,
                degreesPerSecond: 380.0,
                immediate: immediateStop || !canAnimate);

            ModernMotion.SetSpinning(
                ActivitiesRefreshIcon,
                isSpinning: shouldSpinActivitiesRefresh,
                degreesPerSecond: 380.0,
                immediate: immediateStop || !canAnimate || !ActivitiesPopup.IsOpen);

            LoginProgressSpinner.IsActive = shouldSpinLogin;
            LaunchProgressSpinner.IsActive = shouldSpinLaunch;

            var shouldFlow = canAnimate
                && ModernMotion.IsVisualHostVisible(PlayFlowUpperLayer)
                && ModernMotion.IsVisualHostVisible(PlayFlowLowerLayer);
            ModernMotion.SetLoopingFlow(
                PlayFlowUpperLayer,
                active: shouldFlow,
                cycleDistance: PlayFlowCycleWidth,
                periodSeconds: PlayFlowUpperPeriodSeconds);
            ModernMotion.SetLoopingFlow(
                PlayFlowLowerLayer,
                active: shouldFlow,
                cycleDistance: PlayFlowCycleWidth,
                periodSeconds: PlayFlowLowerPeriodSeconds,
                phaseOffsetSeconds: PlayFlowLowerPhaseOffsetSeconds);
            PlayFlowUpperLayer.Opacity = shouldFlow ? 1.0 : 0.0;
            PlayFlowLowerLayer.Opacity = shouldFlow ? 1.0 : 0.0;
        }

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
            ApplyActivePage(ModernSubPage.Home, animate: true);
        }

        /// <summary>
        /// 同步当前窗口最大化状态对应的按钮图标，并辅以轻柔微缩脉冲交代图标变化。
        /// </summary>
        public void UpdateMaximizeIcon(bool isMaximized)
        {
            var changed = _lastMaximizedState.HasValue && _lastMaximizedState.Value != isMaximized;
            _lastMaximizedState = isMaximized;

            MaxIconPath.Data = StreamGeometry.Parse(isMaximized
                ? "M21.5 19.4375H19.4375V21.5H10.5V12.5625H12.5625V10.5H21.5V19.4375ZM11.4629 20.5371H18.4746V13.5254H11.4629V20.5371ZM13.5254 12.5625H19.4375V18.4746H20.5371V11.4629H13.5254V12.5625Z"
                : "M21 21H11V11H21V21ZM12 20H20V12H12V20Z");

            if (changed)
            {
                ModernMotion.PulseIconSwap(MaxIconPath);
            }
        }

        /// <summary>
        /// 释放当前绑定的现代壁纸图像并清理缓存（切回传统模式或窗口关闭时调用）。
        /// </summary>
        public void ReleaseWallpaperVisuals()
        {
            ModernMotion.CancelVisualAnimations(WallpaperOutgoingImage);
            WallpaperImage.Source = null;
            WallpaperOutgoingImage.Source = null;
            ModernMotion.ResetVisualState(WallpaperFadeLayer, opacity: 1.0);
            ModernMotion.ResetVisualState(WallpaperZoomLayer, opacity: 1.0);
            _isWallpaperIntroPending = true;
            _isWallpaperIntroRunning = false;
            WallpaperOutgoingImage.IsVisible = false;
            SubPageBlurredWallpaper.Source = null;
            _hasAppliedInitialWallpaper = false;

            foreach (var glass in _glassPanels)
            {
                glass.BackdropImage = null;
            }

            ModernSettings.ReleaseWallpaperVisuals();
            ModernWallpaperItem.ClearCaches();
        }

        /// <summary>
        /// 根据当前深浅色和壁纸配置同步高清壁纸（双层柔和交叉淡变）、高斯模糊底层、语义化色彩资源与毛玻璃面板材质。
        /// </summary>
        public void RefreshThemeVisuals()
        {
            // 传统模式下不解码现代壁纸与高斯模糊底层，避免启动时额外 CPU/内存开销
            if (Model?.IsModernUi != true)
                return;

            var isDark = Model.IsModernDarkTheme;
            var wallpaperIndex = Model.ModernWallpaperIndex;
            var customWallpaperPath = Model.ModernCustomWallpaperPath;

            var fullWallpaper = ModernWallpaperItem.LoadFullWallpaper(wallpaperIndex, isDark, customWallpaperPath);
            var blurredWallpaper = ModernWallpaperItem.LoadBlurredWallpaper(wallpaperIndex, isDark, customWallpaperPath);

            var previousWallpaper = WallpaperImage.Source as Bitmap;
            var animateTheme = _hasAppliedInitialWallpaper && ModernMotion.IsVisualHostVisible(this);
            var replayWallpaperIntro = animateTheme
                && previousWallpaper != null
                && fullWallpaper != null
                && !ReferenceEquals(previousWallpaper, fullWallpaper);
            ApplyWallpaperWithCrossfade(fullWallpaper, animateTheme);
            ApplyAtmosphereOverlay(isDark, animateTheme);
            SubPageBlurredWallpaper.Source = blurredWallpaper;
            _hasAppliedInitialWallpaper = true;

            ApplyModernPaletteResources(isDark, Model.ModernAccentColor);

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
            InjectTitleIcon.Foreground = utilIconBrush;
            WorldStatusTitleIcon.Foreground = utilIconBrush;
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

            LoginSidebarGlass.TintBrush = new SolidColorBrush(isDark ? Color.Parse("#B80A0A10") : Color.Parse("#CCF2F3F7"));
            var noticeGlassTint = new SolidColorBrush(isDark ? Color.Parse("#780C0C12") : Color.Parse("#9CEEEFF4"));
            NoticeBarGlass.BorderBrush = Brushes.Transparent;
            NoticeBarGlass.TintBrush = noticeGlassTint;
            NoticeListGlass.BorderBrush = Brushes.Transparent;
            NoticeListGlass.TintBrush = noticeGlassTint;
            NoticeExpandGlass.BorderBrush = Brushes.Transparent;
            NoticeExpandGlass.TintBrush = noticeGlassTint;
            NewsPageGlass.TintBrush = new SolidColorBrush(isDark ? Color.Parse("#D616161C") : Color.Parse("#E0F4F5F8"));
            InjectPageGlass.TintBrush = new SolidColorBrush(isDark ? Color.Parse("#D616161C") : Color.Parse("#E0F4F5F8"));
            SettingsModalGlass.TintBrush = new SolidColorBrush(isDark ? Color.Parse("#DE18181F") : Color.Parse("#E6F4F5F8"));
            ActivitiesDropdownGlass.TintBrush = noticeGlassTint;
            LaunchOptionsMenuGlass.TintBrush = noticeGlassTint;
            NoticeMenuGlass.TintBrush = noticeGlassTint;

            SubPageBackdropOverlay.Background = new SolidColorBrush(isDark ? Color.Parse("#A808080C") : Color.Parse("#B8F4F5F8"));
            UpdateSubPageBackdrop(animate: false);
            if (replayWallpaperIntro)
            {
                _isWallpaperIntroRunning = false;
                _isWallpaperIntroPending = true;
            }

            TryStartWallpaperIntro();
        }

        private void TryStartWallpaperIntro()
        {
            if (!_isWallpaperIntroPending || Model?.IsModernUi != true || WallpaperImage.Source == null)
                return;
            // 等待壁纸子图层真正挂入可视树，否则宿主将不可见并导致动画瞬间落位
            if (!ModernMotion.IsVisualHostVisible(WallpaperZoomLayer))
                return;

            _isWallpaperIntroPending = false;
            ModernMotion.ResetVisualState(WallpaperFadeLayer, opacity: 1.0);
            ModernMotion.ResetVisualState(WallpaperZoomLayer, opacity: 1.0);
            if (ModernMotion.IsReducedMotion)
                return;

            WallpaperFadeLayer.Opacity = 0.0;
            var slot = ModernMotion.EnsureTransformSlot(WallpaperZoomLayer);
            slot.Scale.ScaleX = WallpaperIntroStartScale;
            slot.Scale.ScaleY = WallpaperIntroStartScale;
            _isWallpaperIntroRunning = true;
            ModernMotion.AnimateTo(
                WallpaperFadeLayer,
                targetOpacity: 1.0,
                duration: WallpaperIntroFadeDuration,
                easing: ModernEasingKind.MicroEase);
            ModernMotion.AnimateTo(
                WallpaperZoomLayer,
                targetScale: WallpaperIntroTargetScale,
                duration: WallpaperIntroDuration,
                easing: ModernEasingKind.MicroEase,
                onCompleted: () => _isWallpaperIntroRunning = false);
        }

        private void ApplyWallpaperWithCrossfade(Bitmap? nextBitmap, bool animate)
        {
            var previousBitmap = WallpaperImage.Source as Bitmap;
            if (ReferenceEquals(previousBitmap, nextBitmap))
                return;

            WallpaperImage.Source = nextBitmap;

            if (!animate || previousBitmap == null)
            {
                ModernMotion.CancelVisualAnimations(WallpaperOutgoingImage);
                WallpaperOutgoingImage.Source = null;
                WallpaperOutgoingImage.IsVisible = false;
                WallpaperOutgoingImage.Opacity = 0.0;
                return;
            }

            // 将旧壁纸置于顶层并柔和淡出，显露底层新壁纸，全程无黑屏闪帧且可中途打断
            WallpaperOutgoingImage.Source = previousBitmap;
            WallpaperOutgoingImage.IsVisible = true;
            WallpaperOutgoingImage.Opacity = 1.0;

            ModernMotion.AnimateTo(
                WallpaperOutgoingImage,
                targetOpacity: 0.0,
                duration: ModernMotion.WallpaperDuration,
                easing: ModernEasingKind.MicroEase,
                onCompleted: () =>
                {
                    WallpaperOutgoingImage.IsVisible = false;
                    WallpaperOutgoingImage.Source = null;
                });
        }

        private void ApplyAtmosphereOverlay(bool isDark, bool animate)
        {
            if (!animate)
            {
                ModernMotion.CancelVisualAnimations(DarkAtmosphereOverlay);
                ModernMotion.CancelVisualAnimations(LightAtmosphereOverlay);
                DarkAtmosphereOverlay.IsVisible = isDark;
                DarkAtmosphereOverlay.Opacity = isDark ? 1.0 : 0.0;
                LightAtmosphereOverlay.IsVisible = !isDark;
                LightAtmosphereOverlay.Opacity = isDark ? 0.0 : 1.0;
                return;
            }

            if (isDark)
            {
                DarkAtmosphereOverlay.IsVisible = true;
                ModernMotion.AnimateTo(DarkAtmosphereOverlay, targetOpacity: 1.0, duration: ModernMotion.StageDuration, easing: ModernEasingKind.MicroEase);
                ModernMotion.AnimateTo(LightAtmosphereOverlay, targetOpacity: 0.0, duration: ModernMotion.StageDuration, easing: ModernEasingKind.MicroEase,
                    onCompleted: () => LightAtmosphereOverlay.IsVisible = false);
            }
            else
            {
                LightAtmosphereOverlay.IsVisible = true;
                ModernMotion.AnimateTo(LightAtmosphereOverlay, targetOpacity: 1.0, duration: ModernMotion.StageDuration, easing: ModernEasingKind.MicroEase);
                ModernMotion.AnimateTo(DarkAtmosphereOverlay, targetOpacity: 0.0, duration: ModernMotion.StageDuration, easing: ModernEasingKind.MicroEase,
                    onCompleted: () => DarkAtmosphereOverlay.IsVisible = false);
            }
        }

        private void ApplyModernPaletteResources(bool isDark, string accentColor)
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
                SetResourceBrush("ModernPopupBgBrush", "#FF181820");
                SetResourceBrush("ModernPopupBorderBrush", "#FF383846");
                SetResourceBrush("ModernSidebarBgBrush", "#BA121218");
                SetResourceBrush("ModernHoverBgBrush", "#1CFFFFFF");
                SetResourceBrush("ModernSecondaryBtnBgBrush", "#1FFFFFFF");
                SetResourceBrush("ModernSecondaryBtnHoverBgBrush", "#30FFFFFF");
                SetResourceBrush("ModernSeparatorBrush", "#20FFFFFF");
                SetResourceBrush("ModernScrollThumbBrush", "#4DFFFFFF");
                SetResourceBrush("ModernToggleOffBrush", "#FF2D2D36");
                SetResourceBrush("ModernToggleKnobOffBrush", "#FF9E9EA8");
                SetResourceBrush("ModernActivityUrgentBrush", "#FFFF9D5C");
                SetResourceBrush("ModernActivityUrgentBgBrush", "#26FF8A4C");
                SetResourceBrush("ModernActivityUpcomingBrush", "#FFB197FF");
                SetResourceBrush("ModernActivityUpcomingBgBrush", "#247C4BFF");
                SetResourceBrush("ModernNoticeFollowUpBrush", "#FFFFC857");
                SetResourceBrush("ModernNoticeImportantBrush", "#FFFF6B70");
                SetResourceBrush("ModernNoticeDateBrush", "#FFA8A8B8");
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
                SetResourceBrush("ModernPopupBgBrush", "#FFFFFFFF");
                SetResourceBrush("ModernPopupBorderBrush", "#FFD2D2DC");
                SetResourceBrush("ModernSidebarBgBrush", "#CCFFFFFF");
                SetResourceBrush("ModernHoverBgBrush", "#1A000000");
                SetResourceBrush("ModernSecondaryBtnBgBrush", "#14000000");
                SetResourceBrush("ModernSecondaryBtnHoverBgBrush", "#22000000");
                SetResourceBrush("ModernSeparatorBrush", "#1C000000");
                SetResourceBrush("ModernScrollThumbBrush", "#40000000");
                SetResourceBrush("ModernToggleOffBrush", "#FFD0D0DA");
                SetResourceBrush("ModernToggleKnobOffBrush", "#FFFFFFFF");
                SetResourceBrush("ModernActivityUrgentBrush", "#FFD45B12");
                SetResourceBrush("ModernActivityUrgentBgBrush", "#1EE06E28");
                SetResourceBrush("ModernActivityUpcomingBrush", "#FF6232E6");
                SetResourceBrush("ModernActivityUpcomingBgBrush", "#1A7C4BFF");
                SetResourceBrush("ModernNoticeFollowUpBrush", "#FFB26A00");
                SetResourceBrush("ModernNoticeImportantBrush", "#FFD92D35");
                SetResourceBrush("ModernNoticeDateBrush", "#FF4A4A58");
            }

            ApplyModernAccentResources(isDark, ModernAccentPalette.CreateScheme(accentColor));
        }

        private void ApplyModernAccentResources(bool isDark, ModernAccentScheme accent)
        {
            SetResourceBrush("ModernSelectedBgBrush", accent.SelectedBackground(isDark));
            SetResourceBrush("ModernAccentBrush", accent.Base);
            SetResourceBrush("ModernAccentOnColorBrush", accent.OnColor);
            SetResourceBrush("ModernLoginSubmitOnColorBrush", ModernAccentPalette.GetContrastColor(Color.Parse("#FF03C75A")));
            SetResourceBrush("ModernAccentLinkBrush", isDark ? accent.Bright : accent.Link);
            SetResourceBrush("ModernAccentFocusBrush", accent.Focus);
            SetResourceBrush("ModernAccentActiveBgBrush", accent.ActiveBackground);
            SetResourceBrush("ModernAccentActiveHoverBgBrush", accent.ActiveBackgroundHover);
            SetResourceBrush("ModernAccentPlayBorderBrush", accent.PlayBorder);
            SetResourceBrush("ModernAccentPlayHoverBorderBrush", accent.PlayBorderHover);

            SetResourceGradientBrush("ModernAccentGradientBrush", accent.GradientStart, accent.GradientMid, accent.GradientEnd);
            SetResourceFlowBrushes(accent);
            SetResourceRadialBrush("ModernAccentAuroraPrimaryBrush", accent.AuroraPrimary, WithAlpha(accent.AuroraPrimary, 0));
            SetResourceRadialBrush("ModernAccentAuroraSecondaryBrush", accent.AuroraSecondary, WithAlpha(accent.AuroraSecondary, 0));

            Resources["ModernAccentButtonShadow"] = BoxShadows.Parse($"0 4 14 0 {ToHex(accent.ButtonShadowColor)}");
            Resources["ModernAccentPlayShadow"] = BoxShadows.Parse($"0 6 22 0 {ToHex(accent.PlayShadowColor)}");
        }

        private static Color WithAlpha(Color color, byte alpha) =>
            Color.FromArgb(alpha, color.R, color.G, color.B);

        private static string ToHex(Color color) =>
            $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";

        private void SetResourceBrush(string key, string hexColor)
        {
            SetResourceBrush(key, Color.Parse(hexColor));
        }

        private void SetResourceBrush(string key, Color color)
        {
            if (Resources.TryGetValue(key, out var existing) && existing is SolidColorBrush mutableBrush)
            {
                mutableBrush.Color = color;
            }
            else
            {
                Resources[key] = new SolidColorBrush(color);
            }
        }

        private void SetResourceGradientBrush(string key, Color start, Color middle, Color end)
        {
            if (Resources.TryGetValue(key, out var existing)
                && existing is LinearGradientBrush gradient
                && gradient.GradientStops.Count >= 3)
            {
                gradient.GradientStops[0].Color = start;
                gradient.GradientStops[1].Color = middle;
                gradient.GradientStops[2].Color = end;
                return;
            }

            var fallback = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
            };
            fallback.GradientStops.Add(new GradientStop(start, 0.0));
            fallback.GradientStops.Add(new GradientStop(middle, 0.45));
            fallback.GradientStops.Add(new GradientStop(end, 1.0));
            Resources[key] = fallback;
        }

        private void SetResourceFlowBrushes(ModernAccentScheme accent)
        {
            SetResourceFlowRadialBrush("ModernAccentPlayFlowUpperBrush", accent.PlayFlowLight, 0xD9, 0x52);
            SetResourceFlowRadialBrush("ModernAccentPlayFlowLowerBrush", accent.PlayFlowDark, 0xCC, 0x4D);
        }

        private void SetResourceFlowRadialBrush(string key, Color color, byte centerAlpha, byte midAlpha)
        {
            if (Resources.TryGetValue(key, out var existing)
                && existing is RadialGradientBrush gradient
                && gradient.GradientStops.Count >= 3)
            {
                gradient.GradientStops[0].Color = WithAlpha(color, centerAlpha);
                gradient.GradientStops[1].Color = WithAlpha(color, midAlpha);
                gradient.GradientStops[2].Color = WithAlpha(color, 0);
            }
        }

        private void SetResourceRadialBrush(string key, Color centerColor, Color edgeColor)
        {
            if (Resources.TryGetValue(key, out var existing)
                && existing is RadialGradientBrush gradient
                && gradient.GradientStops.Count >= 2)
            {
                gradient.GradientStops[0].Color = centerColor;
                gradient.GradientStops[1].Color = edgeColor;
            }
        }

        private void OnDataContextChanged(object? sender, EventArgs e)
        {
            if (_boundViewModel != null)
            {
                _boundViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            }

            if (_boundNewsViewModel != null)
            {
                _boundNewsViewModel.PropertyChanged -= OnNewsViewModelPropertyChanged;
            }

            if (_boundActivitiesViewModel != null)
            {
                _boundActivitiesViewModel.PropertyChanged -= OnActivitiesViewModelPropertyChanged;
            }

            _boundViewModel = DataContext as MainWindowViewModel;
            _boundNewsViewModel = _boundViewModel?.News;
            _boundActivitiesViewModel = _boundViewModel?.Activities;

            if (_boundViewModel != null)
            {
                _boundViewModel.PropertyChanged += OnViewModelPropertyChanged;
            }

            if (_boundNewsViewModel != null)
            {
                _boundNewsViewModel.PropertyChanged += OnNewsViewModelPropertyChanged;
            }

            if (_boundActivitiesViewModel != null)
            {
                _boundActivitiesViewModel.PropertyChanged += OnActivitiesViewModelPropertyChanged;
            }

            RefreshThemeVisuals();

            if (_boundViewModel != null)
            {
                SyncLoginCardIndex(_boundViewModel.LoginCardTransitionerIndex, animate: false);
                SyncLoginStage(_boundViewModel.IsModernLoggedIn, animate: false);
                SyncLaunchingVisualState(_boundViewModel.IsLaunchingGame, animate: false);
                SyncRefreshingVisualState(_boundViewModel.IsRefreshingContent);
                _hasAppliedInitialStage = true;
            }

            if (_boundNewsViewModel != null)
            {
                _lastNoticeTitle = _boundNewsViewModel.CurrentNoticeTitle;
                NoticeCurrentText.Text = _lastNoticeTitle;
                _lastBannerTitle = _boundNewsViewModel.CurrentBannerTitle;
                BannerCurrentTitle.Text = _lastBannerTitle;
                _currentBannerBitmap = CachedRawByteArrayToBitmapConverter.DecodeCached(_boundNewsViewModel.CurrentBannerImageBytes);
                BannerCurrentImage.Source = _currentBannerBitmap;
            }

            UpdateNavIndicators();
            var restoreNoticeListExpanded = _boundViewModel?.GetModernNoticeListExpanded() == true;
            SetNoticeListExpanded(restoreNoticeListExpanded, animate: false, persist: false);
            ApplyNoticePosition(_boundViewModel?.GetModernNoticePosition() ?? ModernNoticePosition.TopLeft);
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (Model == null)
                return;

            if (e.PropertyName == nameof(MainWindowViewModel.IsModernUi))
            {
                if (Model.IsModernUi)
                    RefreshThemeVisuals();
                else
                    ReleaseWallpaperVisuals();
            }
            else if (e.PropertyName is nameof(MainWindowViewModel.ModernThemeMode)
                or nameof(MainWindowViewModel.ModernAccentColor)
                or nameof(MainWindowViewModel.ModernWallpaperIndex)
                or nameof(MainWindowViewModel.ModernCustomWallpaperPath)
                or nameof(MainWindowViewModel.IsModernDarkTheme))
            {
                RefreshThemeVisuals();
            }
            else if (e.PropertyName == nameof(MainWindowViewModel.IsModernLoggedIn))
            {
                // 登录成功或切换账号返回登录页时，平滑衔接双阶段并重置二级视图
                ApplyActivePage(ModernSubPage.Home, animate: false);
                SyncLoginStage(Model.IsModernLoggedIn, animate: _hasAppliedInitialStage);
                InvalidateAllGlassPanels();
            }
            else if (e.PropertyName == nameof(MainWindowViewModel.IsInjectMode))
            {
                UpdateNavIndicators();
            }
            else if (e.PropertyName == nameof(MainWindowViewModel.LoginCardTransitionerIndex))
            {
                SyncLoginCardIndex(Model.LoginCardTransitionerIndex, animate: true);
            }
            else if (e.PropertyName == nameof(MainWindowViewModel.IsLaunchingGame))
            {
                SyncLaunchingVisualState(Model.IsLaunchingGame, animate: true);
            }
            else if (e.PropertyName == nameof(MainWindowViewModel.IsRefreshingContent))
            {
                SyncRefreshingVisualState(Model.IsRefreshingContent);
            }
        }

        private void OnNewsViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_boundNewsViewModel == null)
                return;

            if (e.PropertyName == nameof(NewsViewModel.CurrentNoticeTitle))
            {
                TransitionNoticePage(_boundNewsViewModel.CurrentNoticeTitle, _boundNewsViewModel.LastNoticeDirection);
            }
            else if (e.PropertyName == nameof(NewsViewModel.BannerRevision))
            {
                TransitionBannerPage(
                    _boundNewsViewModel.CurrentBannerImageBytes,
                    _boundNewsViewModel.CurrentBannerTitle,
                    _boundNewsViewModel.LastBannerDirection);
            }
        }

        /// <summary>
        /// 按语义方向切换登录侧栏内部卡片（主表单 -> 登录中/扫码/注入/验证码 属于前进，回到主表单属于返回）。
        /// </summary>
        private void SyncLoginCardIndex(int targetIndex, bool animate)
        {
            var currentIndex = ModernLoginCardCarousel.SelectedIndex;
            if (currentIndex == targetIndex)
                return;

            if (ModernLoginCardCarousel.PageTransition is ModernDirectionalTransition transition)
            {
                if (animate)
                {
                    const int mainPageIndex = (int)MainWindowViewModel.LoginCard.MainPage;
                    if (currentIndex == mainPageIndex && targetIndex != mainPageIndex)
                        transition.NextForwardOverride = true;
                    else if (currentIndex != mainPageIndex && targetIndex == mainPageIndex)
                        transition.NextForwardOverride = false;
                    else
                        transition.NextForwardOverride = targetIndex > currentIndex;
                }
                else
                {
                    transition.NextForwardOverride = null;
                }
            }

            ModernLoginCardCarousel.SelectedIndex = targetIndex;
            SyncContinuousAnimations();
        }

        /// <summary>
        /// 登录前阶段与登录后大厅阶段之间的空间衔接过渡（支持中途打断，无生硬瞬切）。
        /// </summary>
        private void SyncLoginStage(bool isLoggedIn, bool animate)
        {
            if (!isLoggedIn)
                CloseActivitiesPopup();

            if (!animate || !ModernMotion.IsVisualHostVisible(this))
            {
                ModernMotion.ResetVisualState(LoginStageRoot, opacity: isLoggedIn ? 0.0 : 1.0);
                ModernMotion.ResetVisualState(LoginSidebarHost, opacity: 1.0);
                ModernMotion.ResetVisualState(LobbyStageRoot, opacity: isLoggedIn ? 1.0 : 0.0);
                ModernMotion.ResetVisualState(LobbyHeaderBar, opacity: 1.0);
                ModernMotion.ResetVisualState(LobbyTitleLeftGroup, opacity: isLoggedIn ? 1.0 : 0.0);
                ModernMotion.ResetVisualState(TitleBarLabel, opacity: isLoggedIn ? 1.0 : 0.0);

                LoginStageRoot.IsVisible = !isLoggedIn;
                LoginStageRoot.IsHitTestVisible = !isLoggedIn;
                LobbyStageRoot.IsVisible = isLoggedIn;
                LobbyStageRoot.IsHitTestVisible = isLoggedIn;
                LobbyTitleLeftGroup.IsVisible = isLoggedIn;
                TitleBarLabel.IsVisible = isLoggedIn;
                SyncContinuousAnimations();
                return;
            }

            if (isLoggedIn)
            {
                // 登录成功 -> 侧栏轻柔右移淡出，大厅顶栏与主页边缘元素由自然锚点顺滑显现
                ModernMotion.AnimateTo(
                    LoginSidebarHost,
                    targetOpacity: 0.0,
                    targetTranslateX: 22.0,
                    duration: ModernMotion.SurfaceExitDuration,
                    easing: ModernEasingKind.ExitEase);
                ModernMotion.HideSurface(
                    LoginStageRoot,
                    toTranslateX: 0.0,
                    toTranslateY: 0.0,
                    toScale: 1.0,
                    duration: ModernMotion.SurfaceExitDuration,
                    onCompleted: () => ModernMotion.ResetVisualState(LoginSidebarHost, opacity: 1.0));

                LobbyStageRoot.IsVisible = false;
                ModernMotion.ShowSurface(
                    LobbyStageRoot,
                    fromTranslateX: 0.0,
                    fromTranslateY: 0.0,
                    fromScale: 0.99,
                    duration: ModernMotion.StageDuration);
                LobbyHeaderBar.Opacity = 0.0;
                ModernMotion.ShowSurface(
                    LobbyHeaderBar,
                    fromTranslateX: 0.0,
                    fromTranslateY: -8.0,
                    fromScale: 1.0,
                    duration: ModernMotion.StageDuration);
                ModernMotion.ShowSurface(
                    LobbyTitleLeftGroup,
                    fromTranslateX: -6.0,
                    fromTranslateY: 0.0,
                    fromScale: 1.0,
                    duration: ModernMotion.ContentSwapDuration);
                ModernMotion.ShowSurface(
                    TitleBarLabel,
                    fromTranslateX: 0.0,
                    fromTranslateY: -4.0,
                    fromScale: 1.0,
                    duration: ModernMotion.ContentSwapDuration);
            }
            else
            {
                // 退出/切换账号 -> 大厅轻退，右侧登录毛玻璃栏优雅滑入
                ModernMotion.HideSurface(
                    LobbyStageRoot,
                    toTranslateX: 0.0,
                    toTranslateY: 0.0,
                    toScale: 0.99,
                    duration: ModernMotion.SurfaceExitDuration);
                ModernMotion.HideSurface(
                    LobbyTitleLeftGroup,
                    toTranslateX: -6.0,
                    toTranslateY: 0.0,
                    toScale: 1.0,
                    duration: ModernMotion.MicroDuration);
                ModernMotion.HideSurface(
                    TitleBarLabel,
                    toTranslateX: 0.0,
                    toTranslateY: -4.0,
                    toScale: 1.0,
                    duration: ModernMotion.MicroDuration);

                LoginStageRoot.IsVisible = false;
                ModernMotion.ShowSurface(
                    LoginStageRoot,
                    fromTranslateX: 0.0,
                    fromTranslateY: 0.0,
                    fromScale: 1.0,
                    duration: ModernMotion.SurfaceEnterDuration);
                LoginSidebarHost.Opacity = 0.0;
                ModernMotion.ShowSurface(
                    LoginSidebarHost,
                    fromTranslateX: 20.0,
                    fromTranslateY: 0.0,
                    fromScale: 1.0,
                    duration: ModernMotion.StageDuration);
            }

            SyncContinuousAnimations();
        }

        /// <summary>
        /// 切换启动大按钮在“开始游戏”与“正在启动...”之间的柔和过渡与极光呼吸提示。
        /// </summary>
        private void SyncLaunchingVisualState(bool isLaunching, bool animate)
        {
            var canAnimate = CanRunContinuousAnimations();
            LaunchProgressSpinner.IsActive = isLaunching && canAnimate && Model?.IsModernLoggedIn == true;
            ModernMotion.SetPulseOpacity(
                PlayAuroraGlow,
                active: isLaunching && canAnimate,
                minOpacity: 0.45,
                maxOpacity: 0.85,
                periodSeconds: 1.5,
                restoreOpacity: 0.55,
                immediate: !canAnimate);

            if (!animate || !ModernMotion.IsVisualHostVisible(this))
            {
                ModernMotion.ResetVisualState(PlayIdleContent, opacity: isLaunching ? 0.0 : 1.0);
                ModernMotion.ResetVisualState(PlayLaunchingContent, opacity: isLaunching ? 1.0 : 0.0);
                PlayIdleContent.IsVisible = !isLaunching;
                PlayLaunchingContent.IsVisible = isLaunching;
                return;
            }

            if (isLaunching)
            {
                ModernMotion.HideSurface(PlayIdleContent, toTranslateX: 0.0, toTranslateY: -5.0, toScale: 0.94, duration: ModernMotion.FastMicroDuration);
                ModernMotion.ShowSurface(PlayLaunchingContent, fromTranslateX: 0.0, fromTranslateY: 5.0, fromScale: 0.94, duration: ModernMotion.MicroDuration);
            }
            else
            {
                ModernMotion.HideSurface(PlayLaunchingContent, toTranslateX: 0.0, toTranslateY: 5.0, toScale: 0.94, duration: ModernMotion.FastMicroDuration);
                ModernMotion.ShowSurface(PlayIdleContent, fromTranslateX: 0.0, fromTranslateY: -5.0, fromScale: 0.94, duration: ModernMotion.MicroDuration);
            }
        }

        /// <summary>
        /// 刷新按钮在后台加载公告/大区期间平滑旋转，加载完毕自然滑行归零。
        /// </summary>
        private void SyncRefreshingVisualState(bool isRefreshing)
        {
            var canAnimate = CanRunContinuousAnimations();
            ModernMotion.SetSpinning(RefreshIconPath, isRefreshing && canAnimate, degreesPerSecond: 380.0, immediate: !canAnimate);
        }

        /// <summary>
        /// 左上角公告轮播条整页水平左右滑动切换（喇叭图标与标题作为同一整页平移，支持连点打断）。
        /// </summary>
        private void TransitionNoticePage(string nextTitle, int direction)
        {
            var previous = _lastNoticeTitle;
            _lastNoticeTitle = nextTitle;

            if (string.Equals(previous, nextTitle, StringComparison.Ordinal)
                || !HomePagePanel.IsVisible
                || !ModernMotion.IsVisualHostVisible(this)
                || string.IsNullOrEmpty(previous))
            {
                NoticeCurrentText.Text = nextTitle;
                ModernMotion.ResetVisualState(NoticeCurrentPage, opacity: 1.0);
                NoticeOutgoingPage.IsVisible = false;
                return;
            }

            var pageWidth = NoticeSlideViewport.Bounds.Width > 1.0 ? NoticeSlideViewport.Bounds.Width : 340.0;
            var slideFromX = direction >= 0 ? pageWidth : -pageWidth;

            if (ModernMotion.IsReducedMotion)
            {
                NoticeOutgoingText.Text = previous;
                NoticeOutgoingPage.IsVisible = true;
                ModernMotion.ResetVisualState(NoticeOutgoingPage, opacity: 1.0);
                ModernMotion.AnimateTo(
                    NoticeOutgoingPage,
                    targetOpacity: 0.0,
                    duration: ModernMotion.ReducedFadeDuration,
                    easing: ModernEasingKind.MicroEase,
                    onCompleted: () => NoticeOutgoingPage.IsVisible = false);

                NoticeCurrentText.Text = nextTitle;
                ModernMotion.ResetVisualState(NoticeCurrentPage, opacity: 0.0);
                ModernMotion.AnimateTo(
                    NoticeCurrentPage,
                    targetOpacity: 1.0,
                    duration: ModernMotion.ReducedFadeDuration,
                    easing: ModernEasingKind.MicroEase);
                return;
            }

            // 整页首尾相接左右滑移：旧页向左(或右)滑出，新页紧贴同方向滑入
            NoticeOutgoingText.Text = previous;
            NoticeOutgoingPage.IsVisible = true;
            var outSlot = ModernMotion.EnsureTransformSlot(NoticeOutgoingPage);
            ModernMotion.CancelVisualAnimations(NoticeOutgoingPage);
            outSlot.Translate.X = 0.0;
            outSlot.Translate.Y = 0.0;
            NoticeOutgoingPage.Opacity = 1.0;

            ModernMotion.AnimateTo(
                NoticeOutgoingPage,
                targetOpacity: 1.0,
                targetTranslateX: -slideFromX,
                duration: ModernMotion.StageDuration,
                easing: ModernEasingKind.AppleStandard,
                onCompleted: () =>
                {
                    NoticeOutgoingPage.IsVisible = false;
                    outSlot.Translate.X = 0.0;
                });

            NoticeCurrentText.Text = nextTitle;
            var inSlot = ModernMotion.EnsureTransformSlot(NoticeCurrentPage);
            ModernMotion.CancelVisualAnimations(NoticeCurrentPage);
            inSlot.Translate.X = slideFromX;
            inSlot.Translate.Y = 0.0;
            NoticeCurrentPage.Opacity = 1.0;

            ModernMotion.AnimateTo(
                NoticeCurrentPage,
                targetOpacity: 1.0,
                targetTranslateX: 0.0,
                duration: ModernMotion.StageDuration,
                easing: ModernEasingKind.AppleStandard);
        }

        private void NoticeMenuFlyout_OnOpened(object? sender, EventArgs e)
        {
            if (!ReferenceEquals(NoticeMenuCard.DataContext, DataContext))
                NoticeMenuCard.DataContext = DataContext;

            UpdateNoticeMenuFlyoutPlacement();
            UpdateNoticeMenuState();
            NoticeExpandButtonHost.Classes.Set("modern-notice-menu-open", true);
            Dispatcher.UIThread.Post(() => NoticeMenuGlass.InvalidateIfGeometryChanged(), DispatcherPriority.Render);
        }

        private void NoticeMenuFlyout_OnClosed(object? sender, EventArgs e)
        {
            NoticeExpandButtonHost.Classes.Set("modern-notice-menu-open", false);
        }

        private void NoticeMultiLineToggle_OnClick(object? sender, RoutedEventArgs e)
        {
            if (_isUpdatingNoticeMenuState)
                return;

            SetNoticeListExpanded(NoticeMultiLineToggle.IsChecked == true, animate: true, persist: true);
        }

        private void NoticePositionComboBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingNoticeMenuState || NoticePositionComboBox.SelectedIndex < 0)
                return;

            var position = (ModernNoticePosition)NoticePositionComboBox.SelectedIndex;
            ApplyNoticePosition(position);
            _boundViewModel?.SaveModernNoticePosition(position);
        }

        private void UpdateNoticeMenuState()
        {
            _isUpdatingNoticeMenuState = true;
            try
            {
                NoticeMultiLineToggle.IsChecked = _isNoticeListExpanded;
                NoticePositionComboBox.SelectedIndex = (int)_noticePosition;
            }
            finally
            {
                _isUpdatingNoticeMenuState = false;
            }
        }

        private void UpdateNoticeMenuFlyoutPlacement()
        {
            if (NoticeExpandButton.Flyout is not Flyout flyout)
                return;

            var rightSide = _noticePosition is ModernNoticePosition.TopRight or ModernNoticePosition.BottomRight;
            var bottomSide = _noticePosition is ModernNoticePosition.BottomLeft or ModernNoticePosition.BottomRight;
            flyout.Placement = (rightSide, bottomSide) switch
            {
                (false, false) => PlacementMode.BottomEdgeAlignedRight,
                (true, false) => PlacementMode.BottomEdgeAlignedLeft,
                (false, true) => PlacementMode.TopEdgeAlignedRight,
                (true, true) => PlacementMode.TopEdgeAlignedLeft,
            };
        }

        private void ApplyNoticePosition(ModernNoticePosition position)
        {
            if (!Enum.IsDefined(position))
                position = ModernNoticePosition.TopLeft;

            _noticePosition = position;
            var rightSide = position is ModernNoticePosition.TopRight or ModernNoticePosition.BottomRight;
            var bottomSide = position is ModernNoticePosition.BottomLeft or ModernNoticePosition.BottomRight;

            // 左侧停靠时菜单按钮在右侧；右侧停靠时菜单按钮必须换到左侧。
            var currentIndex = NoticeBarHost.Children.IndexOf(NoticeExpandButtonHost);
            var targetIndex = rightSide ? 0 : NoticeBarHost.Children.Count - 1;
            if (currentIndex != targetIndex)
            {
                NoticeBarHost.Children.Remove(NoticeExpandButtonHost);
                if (rightSide)
                    NoticeBarHost.Children.Insert(0, NoticeExpandButtonHost);
                else
                    NoticeBarHost.Children.Add(NoticeExpandButtonHost);
            }

            NoticeBarHost.HorizontalAlignment = rightSide ? global::Avalonia.Layout.HorizontalAlignment.Right : global::Avalonia.Layout.HorizontalAlignment.Left;
            NoticeBarHost.VerticalAlignment = bottomSide ? global::Avalonia.Layout.VerticalAlignment.Bottom : global::Avalonia.Layout.VerticalAlignment.Top;
            NoticeBarHost.Margin = position switch
            {
                ModernNoticePosition.TopLeft => new Thickness(32, 12, 0, 0),
                ModernNoticePosition.TopRight => new Thickness(0, 12, 32, 0),
                ModernNoticePosition.BottomLeft => new Thickness(32, 0, 0, 124),
                ModernNoticePosition.BottomRight => new Thickness(0, 0, 32, 174),
                _ => new Thickness(32, 0, 0, 124),
            };

            UpdateNoticeMenuFlyoutPlacement();
            UpdateNoticeMenuState();
        }

        private void NoticeListItem_OnClick(object? sender, RoutedEventArgs e)
        {
            // 先让按钮命令打开文章，再收起新闻列表，避免隐藏面板打断命令派发
            Dispatcher.UIThread.Post(() => SetNoticeListExpanded(false, animate: true, persist: true), DispatcherPriority.Normal);
        }

        private void SetNoticeListExpanded(bool expanded, bool animate, bool persist = false)
        {
            if (_isNoticeListExpanded == expanded)
                return;

            _isNoticeListExpanded = expanded;
            if (persist)
                _boundViewModel?.SaveModernNoticeListExpanded(expanded);

            UpdateNoticeMenuState();

            if (!animate || !ModernMotion.IsVisualHostVisible(this))
            {
                SnapPanelVisibility(NoticeBarCard, !expanded);
                SnapPanelVisibility(NoticeListCard, expanded);
            }
            else if (expanded)
            {
                ModernMotion.HideSurface(
                    NoticeBarCard,
                    toTranslateX: 0,
                    toTranslateY: 0,
                    toScale: 1.0,
                    duration: ModernMotion.SurfaceExitDuration);
                ModernMotion.ShowSurface(
                    NoticeListCard,
                    fromTranslateX: 0,
                    fromTranslateY: -4,
                    fromScale: 1.0,
                    duration: ModernMotion.SurfaceEnterDuration);
            }
            else
            {
                ModernMotion.HideSurface(
                    NoticeListCard,
                    toTranslateX: 0,
                    toTranslateY: -4,
                    toScale: 1.0,
                    duration: ModernMotion.SurfaceExitDuration);
                ModernMotion.ShowSurface(
                    NoticeBarCard,
                    fromTranslateX: 0,
                    fromTranslateY: 0,
                    fromScale: 1.0,
                    duration: ModernMotion.SurfaceEnterDuration);
            }

            if (expanded)
                NoticeListScrollViewer.Offset = default;
        }

        /// <summary>
        /// 右下角活动横幅整页左右滑动切换（封面图、渐变遮罩与标题作为同一整体同步平移，命中缓存零重复解码）。
        /// </summary>
        private void TransitionBannerPage(byte[]? nextImageBytes, string nextTitle, int direction)
        {
            var nextBitmap = CachedRawByteArrayToBitmapConverter.DecodeCached(nextImageBytes);
            var previousBitmap = _currentBannerBitmap;
            var previousTitle = _lastBannerTitle;

            var sameContent = ReferenceEquals(previousBitmap, nextBitmap)
                && string.Equals(previousTitle, nextTitle, StringComparison.Ordinal);

            _currentBannerBitmap = nextBitmap;
            _lastBannerTitle = nextTitle;

            BannerCurrentImage.Source = nextBitmap;
            BannerCurrentTitle.Text = nextTitle;

            if (sameContent
                || (previousBitmap == null && string.IsNullOrEmpty(previousTitle))
                || !HomePagePanel.IsVisible
                || !ModernMotion.IsVisualHostVisible(this))
            {
                BannerOutgoingPage.IsVisible = false;
                BannerOutgoingImage.Source = null;
                ModernMotion.ResetVisualState(BannerCurrentPage, opacity: 1.0);
                return;
            }

            var pageWidth = BannerSlideViewport.Bounds.Width > 1.0 ? BannerSlideViewport.Bounds.Width : 270.0;
            var slideFromX = direction >= 0 ? pageWidth : -pageWidth;

            if (ModernMotion.IsReducedMotion)
            {
                BannerOutgoingImage.Source = previousBitmap;
                BannerOutgoingTitle.Text = previousTitle;
                BannerOutgoingPage.IsVisible = true;
                ModernMotion.ResetVisualState(BannerOutgoingPage, opacity: 1.0);
                ModernMotion.AnimateTo(
                    BannerOutgoingPage,
                    targetOpacity: 0.0,
                    duration: ModernMotion.ReducedFadeDuration,
                    easing: ModernEasingKind.MicroEase,
                    onCompleted: () =>
                    {
                        BannerOutgoingPage.IsVisible = false;
                        BannerOutgoingImage.Source = null;
                    });

                ModernMotion.ResetVisualState(BannerCurrentPage, opacity: 0.0);
                ModernMotion.AnimateTo(
                    BannerCurrentPage,
                    targetOpacity: 1.0,
                    duration: ModernMotion.ReducedFadeDuration,
                    easing: ModernEasingKind.MicroEase);
                return;
            }

            // 整页一体化左右滑移：图与字作为一个完整卡片页面紧贴推进，彻底消除分家割裂感
            BannerOutgoingImage.Source = previousBitmap;
            BannerOutgoingTitle.Text = previousTitle;
            BannerOutgoingPage.IsVisible = true;
            var outSlot = ModernMotion.EnsureTransformSlot(BannerOutgoingPage);
            ModernMotion.CancelVisualAnimations(BannerOutgoingPage);
            outSlot.Translate.X = 0.0;
            outSlot.Translate.Y = 0.0;
            BannerOutgoingPage.Opacity = 1.0;

            ModernMotion.AnimateTo(
                BannerOutgoingPage,
                targetOpacity: 1.0,
                targetTranslateX: -slideFromX,
                duration: ModernMotion.StageDuration,
                easing: ModernEasingKind.AppleStandard,
                onCompleted: () =>
                {
                    BannerOutgoingPage.IsVisible = false;
                    BannerOutgoingImage.Source = null;
                    outSlot.Translate.X = 0.0;
                });

            var inSlot = ModernMotion.EnsureTransformSlot(BannerCurrentPage);
            ModernMotion.CancelVisualAnimations(BannerCurrentPage);
            inSlot.Translate.X = slideFromX;
            inSlot.Translate.Y = 0.0;
            BannerCurrentPage.Opacity = 1.0;

            ModernMotion.AnimateTo(
                BannerCurrentPage,
                targetOpacity: 1.0,
                targetTranslateX: 0.0,
                duration: ModernMotion.StageDuration,
                easing: ModernEasingKind.AppleStandard);
        }

        private void InvalidateAllGlassPanels()
        {
            foreach (var glass in _glassPanels)
            {
                glass.InvalidateIfGeometryChanged();
            }
        }

        /// <summary>
        /// 统一编排主页 / 公告动态 / 注入器 / 设置弹窗之间的层级切换动效（全程可打断）。
        /// </summary>
        private void ApplyActivePage(ModernSubPage page, bool animate = true)
        {
            CloseActivitiesPopup();

            // 离开登录后大厅的注入器页面时，停止后台游戏进程轮询
            if (_currentPage == ModernSubPage.Inject && page != ModernSubPage.Inject && Model?.IsInjectMode == true)
            {
                Model.SwitchCard(MainWindowViewModel.LoginCard.MainPage);
            }

            var wasHome = _currentPage == ModernSubPage.Home;
            if (page != ModernSubPage.Home)
                SetNoticeListExpanded(false, animate: false, persist: false);
            else if (!wasHome)
                SetNoticeListExpanded(_boundViewModel?.GetModernNoticeListExpanded() == true, animate: false, persist: false);

            var shouldAnimate = animate && _currentPage != page && ModernMotion.IsVisualHostVisible(this);
            _currentPage = page;

            var showLoginContent = page != ModernSubPage.Settings;
            var showLobbyHeader = page != ModernSubPage.Settings;
            var showHome = page == ModernSubPage.Home;
            var showNews = page == ModernSubPage.News;
            var showInject = page == ModernSubPage.Inject;
            var showSettings = page == ModernSubPage.Settings;

            if (!shouldAnimate)
            {
                SnapPanelVisibility(LoginContentPanel, showLoginContent);
                SnapPanelVisibility(LobbyHeaderBar, showLobbyHeader);
                SnapPanelVisibility(HomePagePanel, showHome);
                SnapPanelVisibility(NewsPagePanel, showNews);
                SnapPanelVisibility(InjectPagePanel, showInject);
                SnapPanelVisibility(SettingsModalPanel, showSettings);
            }
            else
            {
                // 登录层与大厅顶栏随设置弹窗开关柔化退隐/回归
                if (showLoginContent)
                    ModernMotion.ShowSurface(LoginContentPanel, fromTranslateX: 0, fromTranslateY: 0, fromScale: 0.99, duration: ModernMotion.ContentSwapDuration);
                else
                    ModernMotion.HideSurface(LoginContentPanel, toTranslateX: 0, toTranslateY: 0, toScale: 0.99, duration: ModernMotion.SurfaceExitDuration);

                if (showLobbyHeader)
                    ModernMotion.ShowSurface(LobbyHeaderBar, fromTranslateX: 0, fromTranslateY: -6, fromScale: 1.0, duration: ModernMotion.ContentSwapDuration);
                else
                    ModernMotion.HideSurface(LobbyHeaderBar, toTranslateX: 0, toTranslateY: -6, toScale: 1.0, duration: ModernMotion.SurfaceExitDuration);

                // 主页：退居二级视图后方时微缩淡出，返回主页时轻盈回归
                if (showHome)
                    ModernMotion.ShowSurface(HomePagePanel, fromTranslateX: 0, fromTranslateY: 0, fromScale: 0.985, duration: ModernMotion.ContentSwapDuration);
                else
                    ModernMotion.HideSurface(HomePagePanel, toTranslateX: 0, toTranslateY: 0, toScale: 0.985, duration: ModernMotion.SurfaceExitDuration);

                // 公告动态页：自微下方平滑上浮呈现
                if (showNews)
                    ModernMotion.ShowSurface(NewsPagePanel, fromTranslateX: 0, fromTranslateY: 14, fromScale: 0.988, duration: ModernMotion.SurfaceEnterDuration);
                else
                    ModernMotion.HideSurface(NewsPagePanel, toTranslateX: 0, toTranslateY: 10, toScale: 0.988, duration: ModernMotion.SurfaceExitDuration);

                // 注入器浮层：居中轻盈缩放浮现
                if (showInject)
                    ModernMotion.ShowSurface(InjectPagePanel, fromTranslateX: 0, fromTranslateY: 10, fromScale: 0.968, duration: ModernMotion.SurfaceEnterDuration);
                else
                    ModernMotion.HideSurface(InjectPagePanel, toTranslateX: 0, toTranslateY: 8, toScale: 0.975, duration: ModernMotion.SurfaceExitDuration);

                // 设置大弹窗：居中优雅浮现，关闭时干脆退场
                if (showSettings)
                    ModernMotion.ShowSurface(SettingsModalPanel, fromTranslateX: 0, fromTranslateY: 10, fromScale: 0.968, duration: ModernMotion.SurfaceEnterDuration);
                else
                    ModernMotion.HideSurface(SettingsModalPanel, toTranslateX: 0, toTranslateY: 8, toScale: 0.975, duration: ModernMotion.SurfaceExitDuration);
            }

            UpdateSubPageBackdrop(animate: shouldAnimate);
            UpdateNavIndicators();
        }

        private static void SnapPanelVisibility(Visual visual, bool visible)
        {
            ModernMotion.ResetVisualState(visual, opacity: visible ? 1.0 : 0.0);
            visual.IsVisible = visible;
            if (visual is InputElement input)
                input.IsHitTestVisible = visible;
        }

        private void UpdateSubPageBackdrop(bool animate)
        {
            var isSubPage = _currentPage != ModernSubPage.Home;

            if (!animate || !ModernMotion.IsVisualHostVisible(this))
            {
                ModernMotion.CancelVisualAnimations(SubPageBlurredWallpaper);
                ModernMotion.CancelVisualAnimations(SubPageBackdropOverlay);
                SubPageBlurredWallpaper.IsVisible = isSubPage;
                SubPageBlurredWallpaper.Opacity = isSubPage ? 1.0 : 0.0;
                SubPageBackdropOverlay.IsVisible = isSubPage;
                SubPageBackdropOverlay.Opacity = isSubPage ? 1.0 : 0.0;
            }
            else if (isSubPage)
            {
                SubPageBlurredWallpaper.IsVisible = true;
                SubPageBackdropOverlay.IsVisible = true;
                ModernMotion.AnimateTo(SubPageBlurredWallpaper, targetOpacity: 1.0, duration: ModernMotion.SurfaceEnterDuration, easing: ModernEasingKind.MicroEase);
                ModernMotion.AnimateTo(SubPageBackdropOverlay, targetOpacity: 1.0, duration: ModernMotion.SurfaceEnterDuration, easing: ModernEasingKind.MicroEase);
            }
            else
            {
                ModernMotion.AnimateTo(SubPageBlurredWallpaper, targetOpacity: 0.0, duration: ModernMotion.SurfaceExitDuration, easing: ModernEasingKind.ExitEase,
                    onCompleted: () => SubPageBlurredWallpaper.IsVisible = false);
                ModernMotion.AnimateTo(SubPageBackdropOverlay, targetOpacity: 0.0, duration: ModernMotion.SurfaceExitDuration, easing: ModernEasingKind.ExitEase,
                    onCompleted: () => SubPageBackdropOverlay.IsVisible = false);
            }

            BackNavButton.Opacity = isSubPage ? 1.0 : 0.36;
            BackNavButton.IsHitTestVisible = isSubPage;
        }

        private void UpdateNavIndicators()
        {
            HomeNavButton.Classes.Set("active", _currentPage == ModernSubPage.Home);
            NewsNavButton.Classes.Set("active", _currentPage == ModernSubPage.News);

            var isInjectActive = _currentPage == ModernSubPage.Inject
                || (Model?.IsModernLoggedIn != true && Model?.IsInjectMode == true && _currentPage != ModernSubPage.Settings);
            TitleInjectButton.Classes.Set("active", isInjectActive);

            // 设置按钮高亮 + 齿轮轻微转动 60° 明确指示设置浮层处于打开态
            var isSettingsOpen = _currentPage == ModernSubPage.Settings;
            TitleSettingsButton.Classes.Set("active", isSettingsOpen);
            ModernMotion.AnimateTo(
                SettingsTitleIconPath,
                targetAngle: isSettingsOpen ? 60.0 : 0.0,
                duration: ModernMotion.ContentSwapDuration,
                easing: ModernEasingKind.AppleStandard);
        }

        private void PlayButton_OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (ModernMotion.IsReducedMotion || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;

            PlayButtonShell.RenderTransform = TransformOperations.Parse("scale(0.985)");
        }

        private void PlayButton_OnPointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            PlayButtonShell.RenderTransform = TransformOperations.Parse("scale(1)");
        }

        private void PlayButton_OnPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
        {
            PlayButtonShell.RenderTransform = TransformOperations.Parse("scale(1)");
        }

        private void LaunchOptionsFlyout_OnOpened(object? sender, EventArgs e)
        {
            if (!ReferenceEquals(LaunchOptionsMenuCard.DataContext, DataContext))
                LaunchOptionsMenuCard.DataContext = DataContext;

            Dispatcher.UIThread.Post(() => LaunchOptionsMenuGlass.InvalidateIfGeometryChanged(), DispatcherPriority.Render);

            ModernMotion.AnimateTo(
                LaunchOptionsChevron,
                targetAngle: 180.0,
                duration: ModernMotion.MicroDuration,
                easing: ModernEasingKind.AppleStandard);
        }

        private void LaunchOptionsFlyout_OnClosed(object? sender, EventArgs e)
        {
            ModernMotion.AnimateTo(
                LaunchOptionsChevron,
                targetAngle: 0.0,
                duration: ModernMotion.MicroDuration,
                easing: ModernEasingKind.AppleStandard);
        }

        private void LaunchMenuItem_OnClick(object? sender, RoutedEventArgs e)
        {
            // Button.Click 早于 Button.Command 执行：若此处同步 Hide()，Popup 卸载会清空 DataContext 导致 Command 失效，
            // 因此延后到本轮点击派发完成后再收起菜单，保证菜单内全部命令正常触发。
            Dispatcher.UIThread.Post(() => LaunchOptionsButton.Flyout?.Hide(), DispatcherPriority.Normal);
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

        private void ActivitiesTrigger_OnPointerEntered(object? sender, PointerEventArgs e)
        {
            _activitiesCloseTimer.Stop();
            if (!ActivitiesPopup.IsOpen)
            {
                _activitiesPinnedByClick = false;
                _activitiesOpenedByHoverTicks = Environment.TickCount64;
                ActivitiesPopup.IsOpen = true;
            }
        }

        private void ActivitiesTrigger_OnPointerExited(object? sender, PointerEventArgs e)
        {
            if (!_activitiesPinnedByClick && ActivitiesPopup.IsOpen)
            {
                _activitiesCloseTimer.Stop();
                _activitiesCloseTimer.Start();
            }
        }

        private void ActivitiesDropdown_OnPointerEntered(object? sender, PointerEventArgs e)
        {
            _activitiesCloseTimer.Stop();
        }

        private void ActivitiesDropdown_OnPointerExited(object? sender, PointerEventArgs e)
        {
            if (!_activitiesPinnedByClick && ActivitiesPopup.IsOpen)
            {
                _activitiesCloseTimer.Stop();
                _activitiesCloseTimer.Start();
            }
        }

        private void ActivitiesNavButton_OnClick(object? sender, RoutedEventArgs e)
        {
            _activitiesCloseTimer.Stop();

            if (!ActivitiesPopup.IsOpen)
            {
                _activitiesPinnedByClick = true;
                ActivitiesPopup.IsOpen = true;
                return;
            }

            // 刚因悬停展开瞬间随即点击按钮时，升级为固定展开态，避免误判为“立即收起”
            if (!_activitiesPinnedByClick && (Environment.TickCount64 - _activitiesOpenedByHoverTicks) < 350)
            {
                _activitiesPinnedByClick = true;
                return;
            }

            CloseActivitiesPopup();
        }

        private void OnActivitiesViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ModernActivitiesViewModel.IsLoading))
            {
                SyncContinuousAnimations();
            }
        }

        private void ActivitiesPopup_OnOpened(object? sender, EventArgs e)
        {
            if (!ReferenceEquals(ActivitiesDropdownCard.DataContext, DataContext))
                ActivitiesDropdownCard.DataContext = DataContext;

            Model?.Activities.OnPopupOpened();
            ActivitiesNavButton.Classes.Set("active", true);
            SyncContinuousAnimations();
            Dispatcher.UIThread.Post(() => ActivitiesDropdownGlass.InvalidateIfGeometryChanged(), DispatcherPriority.Render);

            ModernMotion.AnimateTo(
                ActivitiesNavChevron,
                targetAngle: 180.0,
                duration: ModernMotion.MicroDuration,
                easing: ModernEasingKind.AppleStandard);
        }

        private void ActivitiesPopup_OnClosed(object? sender, EventArgs e)
        {
            _activitiesPinnedByClick = false;
            _activitiesCloseTimer.Stop();
            ActivitiesNavButton.Classes.Set("active", false);
            ModernMotion.SetSpinning(ActivitiesRefreshIcon, isSpinning: false, immediate: true);

            ModernMotion.AnimateTo(
                ActivitiesNavChevron,
                targetAngle: 0.0,
                duration: ModernMotion.MicroDuration,
                easing: ModernEasingKind.AppleStandard);
        }

        private void ActivitiesCloseTimer_OnTick(object? sender, EventArgs e)
        {
            _activitiesCloseTimer.Stop();
            if (!_activitiesPinnedByClick && !ActivitiesNavHost.IsPointerOver && !ActivitiesDropdownCard.IsPointerOver)
            {
                ActivitiesPopup.IsOpen = false;
            }
        }

        private void ActivityItem_OnClick(object? sender, RoutedEventArgs e)
        {
            // 延后到 Button.Command 派发完成后收起面板，防止 Popup 卸载提前清空 DataContext
            Dispatcher.UIThread.Post(CloseActivitiesPopup, DispatcherPriority.Normal);
        }

        private void OnRootPointerPressedTunnel(object? sender, PointerPressedEventArgs e)
        {
            if (!ActivitiesPopup.IsOpen)
                return;

            if (e.Source is Visual sourceVisual
                && (IsDescendantOf(sourceVisual, ActivitiesNavHost) || IsDescendantOf(sourceVisual, ActivitiesDropdownCard)))
            {
                return;
            }

            CloseActivitiesPopup();
        }

        private void OnRootKeyDownTunnel(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && ActivitiesPopup.IsOpen)
            {
                CloseActivitiesPopup();
                e.Handled = true;
            }
        }

        private void CloseActivitiesPopup()
        {
            _activitiesCloseTimer.Stop();
            _activitiesPinnedByClick = false;
            if (ActivitiesPopup.IsOpen)
                ActivitiesPopup.IsOpen = false;
        }

        private static bool IsDescendantOf(Visual visual, Visual ancestor)
        {
            Visual? current = visual;
            while (current != null)
            {
                if (ReferenceEquals(current, ancestor))
                    return true;
                current = current.GetVisualParent();
            }

            return false;
        }

        private void TitleInjectButton_OnClick(object? sender, RoutedEventArgs e)
        {
            // 登录/扫码进行中禁止切入注入器，避免误取消登录并被登录收尾逻辑切回登录页
            if (Model == null || Model.IsLoggingIn)
                return;

            // 未登录阶段点击标题栏注入器按钮：关闭设置浮层并在登录侧栏内切换注入器卡片
            if (!Model.IsModernLoggedIn)
            {
                if (_currentPage == ModernSubPage.Settings)
                {
                    ApplyActivePage(ModernSubPage.Home);
                    if (!Model.IsInjectMode)
                        Model.SwitchCard(MainWindowViewModel.LoginCard.InjectMode);
                }
                else
                {
                    Model.InjectModeSwitchCommand.Execute(null);
                }

                UpdateNavIndicators();
                return;
            }

            if (_currentPage == ModernSubPage.Inject)
            {
                ApplyActivePage(ModernSubPage.Home);
                return;
            }

            ApplyActivePage(ModernSubPage.Inject);
            Model.SwitchCard(MainWindowViewModel.LoginCard.InjectMode);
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
    }
}
