#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;
using XIVLauncher.Avalonia.Controls;
using XIVLauncher.Avalonia.Motion;
using XIVLauncher.Avalonia.Services;
using XIVLauncher.Avalonia.Views.Modern;
using XIVLauncher.Avalonia.Views.Modern.Dialogs;
using XIVLauncher.Services;
using XIVLauncher.Settings;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    /// <summary>
    /// 现代主题启动器主壳视图：
    /// 协调标题栏、双层背景壁纸、登录阶段（ModernLoginStageView）、大厅主页（NoticeWidget + BannerCarousel + PlayButton + Activities）、
    /// 以及按需懒加载的公告动态 / 注入器 / 设置子视图；主题与画刷统一交由 ModernThemeController 管理。
    /// </summary>
    public partial class ModernLauncherView : UserControl
    {
        private enum ModernSubPage
        {
            Home = 0,
            News = 1,
            Inject = 2,
            Settings = 3,
            NewsDetail = 4,
            WorldStatus = 5,
        }

        private const double WallpaperIntroStartScale = 1.1;
        private const double WallpaperIntroTargetScale = 1.0;
        private const double PlayFlowCycleWidth = 300.0;
        private const double PlayFlowUpperPeriodSeconds = 6.0;
        private const double PlayFlowLowerPeriodSeconds = 9.5;
        private const double PlayFlowLowerPhaseOffsetSeconds = 2.8;
        private static readonly TimeSpan WallpaperIntroFadeDuration = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan WallpaperIntroDuration = TimeSpan.FromSeconds(10);

        private static readonly StreamGeometry MaximizedIconGeometry = StreamGeometry.Parse(
            "M21.5 19.4375H19.4375V21.5H10.5V12.5625H12.5625V10.5H21.5V19.4375ZM11.4629 20.5371H18.4746V13.5254H11.4629V20.5371ZM13.5254 12.5625H19.4375V18.4746H20.5371V11.4629H13.5254V12.5625Z");
        private static readonly StreamGeometry NormalWindowIconGeometry = StreamGeometry.Parse(
            "M21 21H11V11H21V21ZM12 20H20V12H12V20Z");

        private readonly ModernThemeController _themeController = new();
        private readonly FrostedGlassPanel[] _glassPanels;
        private ModernSubPage _currentPage = ModernSubPage.Home;
        private ModernSubPage _newsDetailReturnPage = ModernSubPage.Home;
        private ModernSubPage _worldStatusReturnPage = ModernSubPage.Home;
        private MainWindowViewModel? _boundViewModel;
        private NewsViewModel? _boundNewsViewModel;
        private ModernActivitiesViewModel? _boundActivitiesViewModel;
        private Window? _hookedWindow;

        // 懒加载二级视图：启动时不构建，首次进入时才实例化
        private ModernNewsPageView? _newsPageView;
        private ModernNewsDetailView? _newsDetailView;
        private ModernInjectPageView? _injectPageView;
        private ModernSettingsView? _modernSettingsView;
        private ModernWorldStatusView? _worldStatusView;

        private bool _hasAppliedInitialStage;
        private bool _hasAppliedInitialWallpaper;
        private bool? _appliedWallpaperDark;
        private int? _appliedWallpaperIndex;
        private string? _appliedCustomWallpaperKey;
        private int _wallpaperLoadGeneration;
        private CancellationTokenSource? _wallpaperLoadCts;
        private Bitmap? _pinnedCurrentWallpaper;
        private Bitmap? _pinnedOutgoingWallpaper;
        private Bitmap? _pinnedBlurredWallpaper;
        private bool _isWallpaperIntroPending = true;
        private bool _isWallpaperIntroRunning;
        private bool? _lastMaximizedState;
        private readonly DispatcherTimer _activitiesCloseTimer;
        private readonly HashSet<Control> _openActivitiesToolTips = new();
        private IDisposable? _toolTipOpenSubscription;
        private bool _activitiesPinnedByClick;
        private long _activitiesOpenedByHoverTicks;
        private Control? _accountSwitcherAnchor;
        private readonly List<OverlayDialogEntry> _overlayDialogStack = new();

        private sealed class OverlayDialogEntry
        {
            public OverlayDialogEntry(
                CustomMessageBoxViewModel viewModel,
                ModernMessageDialogView dialogView,
                Border cardShell,
                FrostedGlassPanel glassPanel,
                TaskCompletionSource<DialogResult> completion)
            {
                ViewModel = viewModel;
                DialogView = dialogView;
                CardShell = cardShell;
                GlassPanel = glassPanel;
                Completion = completion;
            }

            public CustomMessageBoxViewModel ViewModel { get; }
            public ModernMessageDialogView DialogView { get; }
            public Border CardShell { get; }
            public FrostedGlassPanel GlassPanel { get; }
            public TaskCompletionSource<DialogResult> Completion { get; }
            public EventHandler? CloseHandler { get; set; }
            public bool IsClosed { get; set; }
        }

        internal int ThemeRefreshCount => _themeController.ThemeApplyCount;
        internal int WallpaperRefreshCount { get; private set; }

        public event EventHandler<PointerPressedEventArgs>? WindowDragRequested;
        public event EventHandler? MinimizeRequested;
        public event EventHandler? MaximizeToggleRequested;
        public event EventHandler? CloseRequested;
        public event EventHandler? SettingsSaved;
        public event EventHandler? CloseMainWindowGracefully;

        public ModernLauncherView()
        {
            InitializeComponent();
            ApplyPlatformChrome();
            ApplyWindowsChromeRoles();

            _glassPanels =
            [
                LoginStageRoot.SidebarGlass,
                NoticeWidget.BarGlass,
                NoticeWidget.ListGlass,
                NoticeWidget.ExpandGlass,
                NewsPageGlass,
                NewsDetailGlass,
                InjectPageGlass,
                SettingsModalGlass,
                WorldStatusModalGlass,
                ActivitiesDropdownGlass,
                LaunchOptionsMenuGlass,
                AccountSwitcherGlass,
                ModernLoadingOverlayGlass,
            ];

            Resources["ModernGlassBackdropHost"] = BackgroundLayer;
            Resources["ModernGlassBackdropImage"] = null;

            foreach (var glass in _glassPanels)
            {
                glass.BackdropHost = BackgroundLayer;
                glass.BorderBrush = _themeController.GlassBorderBrush;
            }

            ModernRootBorder.Background = _themeController.RootBackgroundBrush;
            TitleBarRegion.Background = _themeController.TitleBarBackgroundBrush;
            BackIconPath.Fill = _themeController.UtilIconBrush;
            RefreshIconPath.Fill = _themeController.UtilIconBrush;
            InjectTitleIcon.Foreground = _themeController.UtilIconBrush;
            WorldStatusTitleIcon.Foreground = _themeController.UtilIconBrush;
            SettingsTitleIconPath.Fill = _themeController.UtilIconBrush;
            MiniIconBar.Background = _themeController.UtilIconBrush;
            MaxIconPath.Fill = _themeController.UtilIconBrush;

            LoginStageRoot.SidebarGlass.TintBrush = _themeController.LoginSidebarTintBrush;
            NoticeWidget.BarGlass.BorderBrush = Brushes.Transparent;
            NoticeWidget.BarGlass.TintBrush = _themeController.NoticeGlassTintBrush;
            NoticeWidget.ListGlass.BorderBrush = Brushes.Transparent;
            NoticeWidget.ListGlass.TintBrush = _themeController.NoticeGlassTintBrush;
            NoticeWidget.ExpandGlass.BorderBrush = Brushes.Transparent;
            NoticeWidget.ExpandGlass.TintBrush = _themeController.NoticeGlassTintBrush;
            NewsPageGlass.TintBrush = _themeController.SubPageGlassTintBrush;
            NewsDetailGlass.TintBrush = _themeController.SubPageGlassTintBrush;
            InjectPageGlass.TintBrush = _themeController.SubPageGlassTintBrush;
            SettingsModalGlass.TintBrush = _themeController.SettingsGlassTintBrush;
            WorldStatusModalGlass.TintBrush = _themeController.SubPageGlassTintBrush;
            ActivitiesDropdownGlass.TintBrush = _themeController.NoticeGlassTintBrush;
            LaunchOptionsMenuGlass.TintBrush = _themeController.NoticeGlassTintBrush;
            AccountSwitcherGlass.TintBrush = _themeController.NoticeGlassTintBrush;
            ModernLoadingOverlayGlass.TintBrush = _themeController.DialogGlassTintBrush;
            SubPageBackdropOverlay.Background = _themeController.SubPageOverlayBrush;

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

        public bool LastSettingsSaveChangedHeadlinesSource => _modernSettingsView?.LastSaveChangedHeadlinesSource == true;

        private void ApplyPlatformChrome()
        {
            if (!OperatingSystem.IsMacOS())
                return;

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
            WindowDecorationProperties.SetElementRole(ModernLoadingOverlay, WindowDecorationsElementRole.User);
            WindowDecorationProperties.SetElementRole(ModernDialogOverlayHost, WindowDecorationsElementRole.User);
            WindowDecorationProperties.SetElementRole(TitleMaximizeButton, WindowDecorationsElementRole.MaximizeButton);
            WindowDecorationProperties.SetElementRole(TitleCloseButton, WindowDecorationsElementRole.CloseButton);
        }

        private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            ModernMotion.ReducedMotionChanged += OnReducedMotionChanged;
            SyncReducedMotionClass(ModernMotion.RefreshSystemReducedMotion());
            _toolTipOpenSubscription?.Dispose();
            _toolTipOpenSubscription = ToolTip.IsOpenProperty.Changed.Subscribe(new ToolTipOpenObserver(this));
            if (_boundNewsViewModel != null)
            {
                _boundNewsViewModel.NewsDetailRequested -= OnNewsDetailRequested;
                _boundNewsViewModel.NewsDetailRequested += OnNewsDetailRequested;
            }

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
            Dispatcher.UIThread.Post(() =>
            {
                SyncContinuousAnimations();
                TryStartWallpaperIntro();
            }, DispatcherPriority.Render);
        }

        private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            ModernMotion.ReducedMotionChanged -= OnReducedMotionChanged;
            _toolTipOpenSubscription?.Dispose();
            _toolTipOpenSubscription = null;
            _openActivitiesToolTips.Clear();
            if (_boundNewsViewModel != null)
                _boundNewsViewModel.NewsDetailRequested -= OnNewsDetailRequested;
            _newsDetailView?.DismissTransientPopupsImmediate();
            _worldStatusView?.DismissTransientPopupsImmediate();
            _boundViewModel?.NewsDetail.CancelPendingLoad();
            _boundViewModel?.WorldStatus.CancelPendingLoad();
            if (_hookedWindow != null)
            {
                _hookedWindow.Activated -= OnHostWindowActivated;
                _hookedWindow.Deactivated -= OnHostWindowDeactivated;
                _hookedWindow.PositionChanged -= OnHostWindowPositionChanged;
                _hookedWindow.PropertyChanged -= OnHostWindowPropertyChanged;
                _hookedWindow = null;
            }

            CloseActivitiesPopup();
            CloseAccountSwitcherPopup();
            DismissAllOverlayDialogsImmediate();
            ModernMotion.SetSpinning(RefreshIconPath, isSpinning: false, immediate: true);
            ModernMotion.SetSpinning(ActivitiesRefreshIcon, isSpinning: false, immediate: true);
            ModernMotion.SetPulseOpacity(PlayAuroraGlow, active: false, minOpacity: 0.45, maxOpacity: 0.85, restoreOpacity: 0.55, immediate: true);
            LoginStageRoot.SetLoginSpinnerActive(false);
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

            if (change.Property == IsVisibleProperty)
            {
                var isVisible = change.GetNewValue<bool>();
                if (!isVisible)
                {
                    CloseActivitiesPopup();
                    CloseAccountSwitcherPopup();
                }
                SyncContinuousAnimations(immediateStop: !isVisible);
            }
        }

        private void OnHostWindowActivated(object? sender, EventArgs e)
        {
            SyncReducedMotionClass(ModernMotion.RefreshSystemReducedMotion());
        }

        private void OnHostWindowDeactivated(object? sender, EventArgs e)
        {
            CloseActivitiesPopup();
            CloseAccountSwitcherPopup();
        }

        private void OnHostWindowPositionChanged(object? sender, PixelPointEventArgs e)
        {
            // 仅跨 TopLevel 弹层需要响应主窗口屏幕坐标平移，常规内嵌面板跳过
            if (ActivitiesPopup.IsOpen)
                ActivitiesDropdownGlass.InvalidateIfGeometryChanged();
            if (AccountSwitcherPopup.IsOpen)
                AccountSwitcherGlass.InvalidateIfGeometryChanged();
        }

        private void OnHostWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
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
        /// 按宿主窗口可见性与当前活跃子页统一同步持续循环动效；流光与光晕由 Compositor 合成线程运行，UI 线程 0 唤醒。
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

            LoginStageRoot.SetLoginSpinnerActive(shouldSpinLogin);
            LaunchProgressSpinner.IsActive = shouldSpinLaunch;
            _worldStatusView?.SyncAnimations();

            var shouldFlow = canAnimate
                && !immediateStop
                && Model?.IsModernLoggedIn == true
                && _currentPage == ModernSubPage.Home
                && ModernMotion.IsVisualEffectivelyActive(PlayFlowUpperLayer)
                && ModernMotion.IsVisualEffectivelyActive(PlayFlowLowerLayer);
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

        public void ReloadSettings()
        {
            _modernSettingsView?.ReloadSettings();
        }

        public void ShowHomePage()
        {
            ApplyActivePage(ModernSubPage.Home, animate: true);
        }

        public void UpdateMaximizeIcon(bool isMaximized)
        {
            var changed = _lastMaximizedState.HasValue && _lastMaximizedState.Value != isMaximized;
            _lastMaximizedState = isMaximized;

            MaxIconPath.Data = isMaximized ? MaximizedIconGeometry : NormalWindowIconGeometry;

            if (changed)
            {
                ModernMotion.PulseIconSwap(MaxIconPath);
            }
        }

        public void ReleaseWallpaperVisuals()
        {
            CancelPendingWallpaperLoad();
            ModernMotion.CancelVisualAnimations(WallpaperOutgoingImage);
            WallpaperImage.Source = null;
            WallpaperOutgoingImage.Source = null;
            ReplacePinnedBitmap(ref _pinnedCurrentWallpaper, null);
            ReplacePinnedBitmap(ref _pinnedOutgoingWallpaper, null);
            ReplacePinnedBitmap(ref _pinnedBlurredWallpaper, null);
            ModernMotion.ResetVisualState(WallpaperFadeLayer, opacity: 1.0);
            ModernMotion.ResetVisualState(WallpaperZoomLayer, opacity: 1.0);
            _isWallpaperIntroPending = true;
            _isWallpaperIntroRunning = false;
            WallpaperOutgoingImage.IsVisible = false;
            SubPageBlurredWallpaper.Source = null;
            _hasAppliedInitialWallpaper = false;
            _appliedWallpaperDark = null;
            _appliedWallpaperIndex = null;
            _appliedCustomWallpaperKey = null;
            _themeController.ResetAppliedState();

            foreach (var glass in _glassPanels)
            {
                glass.BackdropImage = null;
            }
            Resources["ModernGlassBackdropImage"] = null;

            _modernSettingsView?.ReleaseWallpaperVisuals();
            ModernWallpaperItem.ClearCaches();
        }

        /// <summary>
        /// 按变更粒度增量同步壁纸、明暗语义画刷与强调色画刷：
        /// 重复调用自动去重；仅修改强调色时不触碰壁纸与毛玻璃面板。
        /// </summary>
        public void RefreshThemeVisuals()
        {
            if (Model?.IsModernUi != true)
                return;

            var isDark = Model.IsModernDarkTheme;
            var accentColor = Model.ModernAccentColor;
            var wallpaperIndex = Model.ModernWallpaperIndex;
            var customWallpaperPath = Model.ModernCustomWallpaperPath;
            var customWallpaperKey = ModernWallpaperItem.GetCustomWallpaperCacheKey(customWallpaperPath);

            var (themeChanged, _) = _themeController.Apply(Resources, isDark, accentColor);
            var wallpaperChanged = _appliedWallpaperDark != isDark
                || _appliedWallpaperIndex != wallpaperIndex
                || !string.Equals(_appliedCustomWallpaperKey, customWallpaperKey, StringComparison.Ordinal);

            if (!themeChanged && !wallpaperChanged)
                return;

            var animateTheme = _hasAppliedInitialWallpaper && ModernMotion.IsVisualHostVisible(this);

            if (wallpaperChanged)
            {
                WallpaperRefreshCount++;
                _appliedWallpaperDark = isDark;
                _appliedWallpaperIndex = wallpaperIndex;
                _appliedCustomWallpaperKey = customWallpaperKey;

                if (ModernWallpaperItem.TryGetCachedWallpaperPair(wallpaperIndex, isDark, customWallpaperPath, out var cachedFull, out var cachedBlur))
                {
                    CancelPendingWallpaperLoad();
                    Interlocked.Increment(ref _wallpaperLoadGeneration);
                    ApplyLoadedWallpaperPair(cachedFull, cachedBlur, animateTheme);
                }
                else
                {
                    StartAsyncWallpaperLoad(wallpaperIndex, isDark, customWallpaperPath, animateTheme);
                }
            }

            if (themeChanged)
            {
                ApplyAtmosphereOverlay(isDark, animateTheme);
                foreach (var glass in _glassPanels)
                {
                    glass.IsDarkTheme = isDark;
                }

                UpdateSubPageBackdrop(animate: false);
            }

            TryStartWallpaperIntro();
        }

        private ModernNewsPageView EnsureNewsPageView()
        {
            if (_newsPageView != null)
                return _newsPageView;

            _newsPageView = new ModernNewsPageView();
            NewsPageHost.Content = _newsPageView;
            return _newsPageView;
        }

        private ModernNewsDetailView EnsureNewsDetailView()
        {
            if (_newsDetailView != null)
                return _newsDetailView;

            var detailView = new ModernNewsDetailView();
            detailView.CloseRequested += ModernNewsDetail_OnCloseRequested;
            _newsDetailView = detailView;
            NewsDetailHost.Content = detailView;
            return detailView;
        }

        private ModernInjectPageView EnsureInjectPageView()
        {
            if (_injectPageView != null)
                return _injectPageView;

            _injectPageView = new ModernInjectPageView();
            InjectPageHost.Content = _injectPageView;
            return _injectPageView;
        }

        private ModernSettingsView EnsureModernSettingsView()
        {
            if (_modernSettingsView != null)
                return _modernSettingsView;

            var settings = new ModernSettingsView();
            settings.SettingsSaved += ModernSettings_OnSettingsSaved;
            settings.CloseRequested += ModernSettings_OnCloseRequested;
            settings.CloseMainWindowGracefully += ModernSettings_OnCloseMainWindowGracefully;
            _modernSettingsView = settings;
            SettingsModalHost.Content = settings;
            return settings;
        }

        private ModernWorldStatusView EnsureWorldStatusView()
        {
            if (_worldStatusView != null)
                return _worldStatusView;

            var view = new ModernWorldStatusView();
            view.CloseRequested += ModernWorldStatus_OnCloseRequested;
            _worldStatusView = view;
            WorldStatusModalHost.Content = view;
            return view;
        }

        private void CancelPendingWallpaperLoad()
        {
            var cts = Interlocked.Exchange(ref _wallpaperLoadCts, null);
            if (cts != null)
            {
                try
                {
                    cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
                finally
                {
                    cts.Dispose();
                }
            }
        }

        private static void ReplacePinnedBitmap(ref Bitmap? slot, Bitmap? next)
        {
            if (ReferenceEquals(slot, next))
                return;

            var previous = slot;
            if (next != null)
                ModernWallpaperItem.PinActiveBitmap(next);
            slot = next;
            if (previous != null)
                ModernWallpaperItem.UnpinActiveBitmap(previous);
        }

        private void StartAsyncWallpaperLoad(int wallpaperIndex, bool isDark, string? customWallpaperPath, bool animateTheme)
        {
            CancelPendingWallpaperLoad();
            var generation = Interlocked.Increment(ref _wallpaperLoadGeneration);
            var cts = new CancellationTokenSource();
            _wallpaperLoadCts = cts;

            _ = LoadWallpaperPairCoreAsync(wallpaperIndex, isDark, customWallpaperPath, animateTheme, generation, cts.Token);
        }

        private async Task LoadWallpaperPairCoreAsync(
            int wallpaperIndex,
            bool isDark,
            string? customWallpaperPath,
            bool animateTheme,
            int generation,
            CancellationToken cancellationToken)
        {
            try
            {
                var (fullWallpaper, blurredWallpaper) = await ModernWallpaperItem
                    .LoadWallpaperPairAsync(wallpaperIndex, isDark, customWallpaperPath, cancellationToken)
                    .ConfigureAwait(false);

                if (cancellationToken.IsCancellationRequested || Volatile.Read(ref _wallpaperLoadGeneration) != generation)
                    return;

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (cancellationToken.IsCancellationRequested
                        || Volatile.Read(ref _wallpaperLoadGeneration) != generation
                        || Model?.IsModernUi != true)
                    {
                        return;
                    }

                    ApplyLoadedWallpaperPair(fullWallpaper, blurredWallpaper, animateTheme);
                    TryStartWallpaperIntro();
                });
            }
            catch (OperationCanceledException)
            {
                // 快速切换壁纸取消过期任务
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "异步加载现代主题壁纸失败");
                Dispatcher.UIThread.Post(() =>
                {
                    if (Volatile.Read(ref _wallpaperLoadGeneration) == generation)
                    {
                        _appliedWallpaperDark = null;
                        _appliedWallpaperIndex = null;
                        _appliedCustomWallpaperKey = null;
                    }
                });
            }
        }

        private void ApplyLoadedWallpaperPair(Bitmap? fullWallpaper, Bitmap? blurredWallpaper, bool animateTheme)
        {
            var previousWallpaper = WallpaperImage.Source as Bitmap;
            var replayWallpaperIntro = animateTheme
                && previousWallpaper != null
                && fullWallpaper != null
                && !ReferenceEquals(previousWallpaper, fullWallpaper);

            ReplacePinnedBitmap(ref _pinnedBlurredWallpaper, blurredWallpaper);
            ApplyWallpaperWithCrossfade(fullWallpaper, animateTheme);
            SubPageBlurredWallpaper.Source = blurredWallpaper;
            _hasAppliedInitialWallpaper = true;

            foreach (var glass in _glassPanels)
            {
                glass.BackdropImage = blurredWallpaper;
            }
            Resources["ModernGlassBackdropImage"] = blurredWallpaper;

            if (replayWallpaperIntro)
            {
                _isWallpaperIntroRunning = false;
                _isWallpaperIntroPending = true;
            }
        }

        private void TryStartWallpaperIntro()
        {
            if (!_isWallpaperIntroPending || Model?.IsModernUi != true || WallpaperImage.Source == null)
                return;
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

            ReplacePinnedBitmap(ref _pinnedCurrentWallpaper, nextBitmap);
            WallpaperImage.Source = nextBitmap;

            if (!animate || previousBitmap == null)
            {
                ModernMotion.CancelVisualAnimations(WallpaperOutgoingImage);
                WallpaperOutgoingImage.Source = null;
                ReplacePinnedBitmap(ref _pinnedOutgoingWallpaper, null);
                WallpaperOutgoingImage.IsVisible = false;
                WallpaperOutgoingImage.Opacity = 0.0;
                return;
            }

            ReplacePinnedBitmap(ref _pinnedOutgoingWallpaper, previousBitmap);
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
                    ReplacePinnedBitmap(ref _pinnedOutgoingWallpaper, null);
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

        private void OnDataContextChanged(object? sender, EventArgs e)
        {
            if (_boundViewModel != null)
                _boundViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            if (_boundNewsViewModel != null)
            {
                _boundNewsViewModel.PropertyChanged -= OnNewsViewModelPropertyChanged;
                _boundNewsViewModel.NewsDetailRequested -= OnNewsDetailRequested;
            }
            if (_boundActivitiesViewModel != null)
                _boundActivitiesViewModel.PropertyChanged -= OnActivitiesViewModelPropertyChanged;

            _boundViewModel = DataContext as MainWindowViewModel;
            _boundNewsViewModel = _boundViewModel?.News;
            _boundActivitiesViewModel = _boundViewModel?.Activities;

            if (_boundViewModel != null)
                _boundViewModel.PropertyChanged += OnViewModelPropertyChanged;
            if (_boundNewsViewModel != null)
            {
                _boundNewsViewModel.PropertyChanged += OnNewsViewModelPropertyChanged;
                _boundNewsViewModel.NewsDetailRequested += OnNewsDetailRequested;
            }
            if (_boundActivitiesViewModel != null)
                _boundActivitiesViewModel.PropertyChanged += OnActivitiesViewModelPropertyChanged;

            RefreshThemeVisuals();

            if (_boundViewModel != null)
            {
                LoginStageRoot.SyncLoginCardIndex(_boundViewModel.LoginCardTransitionerIndex, animate: false);
                SyncLoginStage(_boundViewModel.IsModernLoggedIn, animate: false);
                SyncLaunchingVisualState(_boundViewModel.IsLaunchingGame, animate: false);
                SyncRefreshingVisualState(_boundViewModel.IsRefreshingContent);
                _hasAppliedInitialStage = true;
            }

            if (_boundNewsViewModel != null)
            {
                NoticeWidget.SetInitialNoticeTitle(_boundNewsViewModel.CurrentNoticeTitle);
                BannerCarousel.SetInitialBanner(_boundNewsViewModel.CurrentBannerImageBytes, _boundNewsViewModel.CurrentBannerTitle);
            }

            UpdateNavIndicators();
            var restoreNoticeListExpanded = _boundViewModel?.GetModernNoticeListExpanded() == true;
            NoticeWidget.SetNoticeListExpanded(restoreNoticeListExpanded, animate: false, persist: false);
            NoticeWidget.ApplyNoticePosition(_boundViewModel?.GetModernNoticePosition() ?? ModernNoticePosition.TopLeft);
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
            else if (e.PropertyName == nameof(MainWindowViewModel.ModernNoticeListExpanded))
            {
                if (_currentPage == ModernSubPage.Home)
                    NoticeWidget.SetNoticeListExpanded(Model.ModernNoticeListExpanded, animate: true, persist: false);
            }
            else if (e.PropertyName == nameof(MainWindowViewModel.ModernNoticePosition))
            {
                NoticeWidget.ApplyNoticePosition(Model.ModernNoticePosition);
            }
            else if (e.PropertyName == nameof(MainWindowViewModel.IsModernLoggedIn))
            {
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
                LoginStageRoot.SyncLoginCardIndex(Model.LoginCardTransitionerIndex, animate: true);
                SyncContinuousAnimations();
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
                NoticeWidget.TransitionNoticePage(
                    _boundNewsViewModel.CurrentNoticeTitle,
                    _boundNewsViewModel.LastNoticeDirection,
                    HomePagePanel.IsVisible);
            }
            else if (e.PropertyName == nameof(NewsViewModel.BannerRevision))
            {
                BannerCarousel.TransitionBannerPage(
                    _boundNewsViewModel.CurrentBannerImageBytes,
                    _boundNewsViewModel.CurrentBannerTitle,
                    _boundNewsViewModel.LastBannerDirection,
                    HomePagePanel.IsVisible);
            }
        }

        private void SyncLoginStage(bool isLoggedIn, bool animate)
        {
            if (!isLoggedIn)
                CloseActivitiesPopup();

            if (!animate || !ModernMotion.IsVisualHostVisible(this))
            {
                ModernMotion.ResetVisualState(LoginStageRoot, opacity: isLoggedIn ? 0.0 : 1.0);
                ModernMotion.ResetVisualState(LoginStageRoot.SidebarHost, opacity: 1.0);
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
                ModernMotion.AnimateTo(
                    LoginStageRoot.SidebarHost,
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
                    onCompleted: () => ModernMotion.ResetVisualState(LoginStageRoot.SidebarHost, opacity: 1.0));

                LobbyStageRoot.IsVisible = false;
                ModernMotion.ShowSurface(LobbyStageRoot, fromTranslateX: 0.0, fromTranslateY: 0.0, fromScale: 0.99, duration: ModernMotion.StageDuration);
                LobbyHeaderBar.Opacity = 0.0;
                ModernMotion.ShowSurface(LobbyHeaderBar, fromTranslateX: 0.0, fromTranslateY: -8.0, fromScale: 1.0, duration: ModernMotion.StageDuration);
                ModernMotion.ShowSurface(LobbyTitleLeftGroup, fromTranslateX: -6.0, fromTranslateY: 0.0, fromScale: 1.0, duration: ModernMotion.ContentSwapDuration);
                ModernMotion.ShowSurface(TitleBarLabel, fromTranslateX: 0.0, fromTranslateY: -4.0, fromScale: 1.0, duration: ModernMotion.ContentSwapDuration);
            }
            else
            {
                ModernMotion.HideSurface(LobbyStageRoot, toTranslateX: 0.0, toTranslateY: 0.0, toScale: 0.99, duration: ModernMotion.SurfaceExitDuration);
                ModernMotion.HideSurface(LobbyTitleLeftGroup, toTranslateX: -6.0, toTranslateY: 0.0, toScale: 1.0, duration: ModernMotion.MicroDuration);
                ModernMotion.HideSurface(TitleBarLabel, toTranslateX: 0.0, toTranslateY: -4.0, toScale: 1.0, duration: ModernMotion.MicroDuration);

                LoginStageRoot.IsVisible = false;
                ModernMotion.ShowSurface(LoginStageRoot, fromTranslateX: 0.0, fromTranslateY: 0.0, fromScale: 1.0, duration: ModernMotion.SurfaceEnterDuration);
                LoginStageRoot.SidebarHost.Opacity = 0.0;
                ModernMotion.ShowSurface(LoginStageRoot.SidebarHost, fromTranslateX: 20.0, fromTranslateY: 0.0, fromScale: 1.0, duration: ModernMotion.StageDuration);
            }

            SyncContinuousAnimations();
        }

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

        private void SyncRefreshingVisualState(bool isRefreshing)
        {
            var canAnimate = CanRunContinuousAnimations();
            ModernMotion.SetSpinning(RefreshIconPath, isRefreshing && canAnimate, degreesPerSecond: 380.0, immediate: !canAnimate);
        }

        private void InvalidateAllGlassPanels()
        {
            foreach (var glass in _glassPanels)
                glass.InvalidateIfGeometryChanged();
        }

        private void ApplyActivePage(ModernSubPage page, bool animate = true)
        {
            CloseActivitiesPopup();
            CloseAccountSwitcherPopup();

            if (_currentPage == ModernSubPage.Inject && page != ModernSubPage.Inject && Model?.IsInjectMode == true)
                Model.SwitchCard(MainWindowViewModel.LoginCard.MainPage);

            // 服务器状态页临时覆盖新闻详情，只有离开文章时才取消加载。
            var previousPage = _currentPage == ModernSubPage.WorldStatus ? _worldStatusReturnPage : _currentPage;
            if (previousPage == ModernSubPage.NewsDetail && page != ModernSubPage.NewsDetail)
            {
                _newsDetailView?.DismissTransientPopupsImmediate();
                if (page != ModernSubPage.WorldStatus)
                    _boundViewModel?.NewsDetail.CancelPendingLoad();
            }

            if (_currentPage == ModernSubPage.WorldStatus && page != ModernSubPage.WorldStatus)
            {
                _worldStatusView?.DismissTransientPopupsImmediate();
                _boundViewModel?.WorldStatus.CancelPendingLoad();
            }

            var wasHome = _currentPage == ModernSubPage.Home;
            if (page != ModernSubPage.Home)
                NoticeWidget.SetNoticeListExpanded(false, animate: false, persist: false);
            else if (!wasHome)
            {
                NoticeWidget.SetNoticeListExpanded(_boundViewModel?.GetModernNoticeListExpanded() == true, animate: false, persist: false);
                NoticeWidget.ApplyNoticePosition(_boundViewModel?.GetModernNoticePosition() ?? ModernNoticePosition.TopLeft);
            }

            var shouldAnimate = animate && _currentPage != page && ModernMotion.IsVisualHostVisible(this);
            _currentPage = page;

            var isSharedModal = page is ModernSubPage.Settings or ModernSubPage.WorldStatus;
            var showLoginContent = !isSharedModal;
            var showLobbyHeader = !isSharedModal;
            var showHome = page == ModernSubPage.Home;
            var showNews = page == ModernSubPage.News;
            var showNewsDetail = page == ModernSubPage.NewsDetail;
            var showInject = page == ModernSubPage.Inject;
            var showSettings = page == ModernSubPage.Settings;
            var showWorldStatus = page == ModernSubPage.WorldStatus;

            if (showNews)
            {
                EnsureNewsPageView();
                _boundNewsViewModel?.EnsureNewsCoversLoaded();
            }
            else if (showNewsDetail)
            {
                EnsureNewsDetailView();
            }
            else if (showInject)
            {
                EnsureInjectPageView();
                Model?.SwitchCard(MainWindowViewModel.LoginCard.InjectMode);
            }
            else if (showSettings)
            {
                EnsureModernSettingsView();
            }
            else if (showWorldStatus)
            {
                EnsureWorldStatusView();
            }

            if (!shouldAnimate)
            {
                SnapPanelVisibility(LoginStageRoot.ContentPanel, showLoginContent);
                SnapPanelVisibility(LobbyHeaderBar, showLobbyHeader);
                SnapPanelVisibility(HomePagePanel, showHome);
                SnapPanelVisibility(NewsPagePanel, showNews);
                SnapPanelVisibility(NewsDetailPanel, showNewsDetail);
                SnapPanelVisibility(InjectPagePanel, showInject);
                SnapPanelVisibility(SettingsModalPanel, showSettings);
                SnapPanelVisibility(WorldStatusModalPanel, showWorldStatus);
            }
            else
            {
                if (showLoginContent)
                    ModernMotion.ShowSurface(LoginStageRoot.ContentPanel, fromTranslateX: 0, fromTranslateY: 0, fromScale: 0.99, duration: ModernMotion.ContentSwapDuration);
                else
                    ModernMotion.HideSurface(LoginStageRoot.ContentPanel, toTranslateX: 0, toTranslateY: 0, toScale: 0.99, duration: ModernMotion.SurfaceExitDuration);

                if (showLobbyHeader)
                    ModernMotion.ShowSurface(LobbyHeaderBar, fromTranslateX: 0, fromTranslateY: -6, fromScale: 1.0, duration: ModernMotion.ContentSwapDuration);
                else
                    ModernMotion.HideSurface(LobbyHeaderBar, toTranslateX: 0, toTranslateY: -6, toScale: 1.0, duration: ModernMotion.SurfaceExitDuration);

                if (showHome)
                    ModernMotion.ShowSurface(HomePagePanel, fromTranslateX: 0, fromTranslateY: 0, fromScale: 0.985, duration: ModernMotion.ContentSwapDuration);
                else
                    ModernMotion.HideSurface(HomePagePanel, toTranslateX: 0, toTranslateY: 0, toScale: 0.985, duration: ModernMotion.SurfaceExitDuration);

                if (showNews)
                    ModernMotion.ShowSurface(NewsPagePanel, fromTranslateX: 0, fromTranslateY: 14, fromScale: 0.988, duration: ModernMotion.SurfaceEnterDuration);
                else
                    ModernMotion.HideSurface(NewsPagePanel, toTranslateX: 0, toTranslateY: 10, toScale: 0.988, duration: ModernMotion.SurfaceExitDuration);

                if (showNewsDetail)
                    ModernMotion.ShowSurface(NewsDetailPanel, fromTranslateX: 0, fromTranslateY: 14, fromScale: 0.988, duration: ModernMotion.SurfaceEnterDuration);
                else
                    ModernMotion.HideSurface(NewsDetailPanel, toTranslateX: 0, toTranslateY: 10, toScale: 0.988, duration: ModernMotion.SurfaceExitDuration);

                if (showInject)
                    ModernMotion.ShowSurface(InjectPagePanel, fromTranslateX: 0, fromTranslateY: 10, fromScale: 0.968, duration: ModernMotion.SurfaceEnterDuration);
                else
                    ModernMotion.HideSurface(InjectPagePanel, toTranslateX: 0, toTranslateY: 8, toScale: 0.975, duration: ModernMotion.SurfaceExitDuration);

                if (showSettings)
                    ModernMotion.ShowSurface(SettingsModalPanel, fromTranslateX: 0, fromTranslateY: 10, fromScale: 0.968, duration: ModernMotion.SurfaceEnterDuration);
                else
                    ModernMotion.HideSurface(SettingsModalPanel, toTranslateX: 0, toTranslateY: 8, toScale: 0.975, duration: ModernMotion.SurfaceExitDuration);

                if (showWorldStatus)
                    ModernMotion.ShowSurface(WorldStatusModalPanel, fromTranslateX: 0, fromTranslateY: 10, fromScale: 0.968, duration: ModernMotion.SurfaceEnterDuration);
                else
                    ModernMotion.HideSurface(WorldStatusModalPanel, toTranslateX: 0, toTranslateY: 8, toScale: 0.975, duration: ModernMotion.SurfaceExitDuration);
            }

            UpdateSubPageBackdrop(animate: shouldAnimate);
            UpdateNavIndicators();
            SyncContinuousAnimations();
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
            NewsNavButton.Classes.Set(
                "active",
                _currentPage == ModernSubPage.News
                || (_currentPage == ModernSubPage.NewsDetail && _newsDetailReturnPage == ModernSubPage.News));

            var isInjectActive = _currentPage == ModernSubPage.Inject
                || (Model?.IsModernLoggedIn != true
                    && Model?.IsInjectMode == true
                    && _currentPage is not (ModernSubPage.Settings or ModernSubPage.WorldStatus));
            TitleInjectButton.Classes.Set("active", isInjectActive);

            TitleWorldStatusButton.Classes.Set("active", _currentPage == ModernSubPage.WorldStatus);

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
            if (_currentPage == ModernSubPage.NewsDetail)
            {
                if (_newsDetailView != null)
                    _newsDetailView.HandleBackNavigation();
                else
                    ApplyActivePage(_newsDetailReturnPage);
                return;
            }

            if (_currentPage == ModernSubPage.WorldStatus)
            {
                if (_worldStatusView != null)
                    _worldStatusView.HandleBackNavigation();
                else
                    ApplyActivePage(_worldStatusReturnPage);
                return;
            }

            if (_currentPage != ModernSubPage.Home)
                ApplyActivePage(ModernSubPage.Home);
        }

        private void OnNewsDetailRequested(object? sender, NewsDetailRequest request)
        {
            if (Model == null)
                return;

            // 记录来源页面（主页或公告动态页），退出详情时原路返回
            if (_currentPage != ModernSubPage.NewsDetail)
            {
                _newsDetailReturnPage = _currentPage == ModernSubPage.News
                    ? ModernSubPage.News
                    : ModernSubPage.Home;
            }

            var returnLabel = _newsDetailReturnPage == ModernSubPage.News ? "返回公告动态" : "返回主页";
            EnsureNewsDetailView();
            Model.NewsDetail.OpenArticle(request, returnLabel);
            ApplyActivePage(ModernSubPage.NewsDetail);
            Dispatcher.UIThread.Post(() => NewsDetailGlass.InvalidateIfGeometryChanged(), DispatcherPriority.Render);
        }

        private void ModernNewsDetail_OnCloseRequested(object? sender, EventArgs e)
        {
            ApplyActivePage(_newsDetailReturnPage);
        }

        private void HomeNavButton_OnClick(object? sender, RoutedEventArgs e) => ApplyActivePage(ModernSubPage.Home);

        private void NewsNavButton_OnClick(object? sender, RoutedEventArgs e) => ApplyActivePage(ModernSubPage.News);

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
                SyncContinuousAnimations();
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
            _openActivitiesToolTips.Clear();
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
            if (!_activitiesPinnedByClick
                && !ActivitiesNavHost.IsPointerOver
                && !ActivitiesDropdownCard.IsPointerOver
                && !HasOpenActivitiesToolTip())
            {
                ActivitiesPopup.IsOpen = false;
            }
        }

        private bool HasOpenActivitiesToolTip()
        {
            _openActivitiesToolTips.RemoveWhere(control => !ToolTip.GetIsOpen(control));
            return _openActivitiesToolTips.Count > 0;
        }

        private void OnAnyToolTipIsOpenChanged(AvaloniaPropertyChangedEventArgs<bool> change)
        {
            if (change.Sender is not Control owner)
                return;

            var isOpen = change.NewValue.GetValueOrDefault();
            if (isOpen)
            {
                if (ActivitiesPopup.IsOpen && IsDescendantOf(owner, ActivitiesDropdownCard))
                {
                    _openActivitiesToolTips.Add(owner);
                    _activitiesCloseTimer.Stop();
                }
            }
            else if (_openActivitiesToolTips.Remove(owner))
            {
                // 光标离开活动项 Tooltip 导致 Tooltip 关闭后，若已不在面板或触发按钮上则按原延迟关闭面板
                if (!_activitiesPinnedByClick
                    && ActivitiesPopup.IsOpen
                    && !ActivitiesNavHost.IsPointerOver
                    && !ActivitiesDropdownCard.IsPointerOver
                    && !HasOpenActivitiesToolTip())
                {
                    _activitiesCloseTimer.Stop();
                    _activitiesCloseTimer.Start();
                }
            }
        }

        private sealed class ToolTipOpenObserver : IObserver<AvaloniaPropertyChangedEventArgs<bool>>
        {
            private readonly ModernLauncherView _owner;

            public ToolTipOpenObserver(ModernLauncherView owner)
            {
                _owner = owner;
            }

            public void OnNext(AvaloniaPropertyChangedEventArgs<bool> value) => _owner.OnAnyToolTipIsOpenChanged(value);
            public void OnError(Exception error) { }
            public void OnCompleted() { }
        }

        private void ActivityItem_OnClick(object? sender, RoutedEventArgs e)
        {
            Dispatcher.UIThread.Post(CloseActivitiesPopup, DispatcherPriority.Normal);
        }

        private void OnRootPointerPressedTunnel(object? sender, PointerPressedEventArgs e)
        {
            var sourceVisual = e.Source as Visual;

            if (ActivitiesPopup.IsOpen
                && (sourceVisual == null
                    || (!IsDescendantOf(sourceVisual, ActivitiesNavHost) && !IsDescendantOf(sourceVisual, ActivitiesDropdownCard))))
            {
                CloseActivitiesPopup();
            }

            if (AccountSwitcherPopup.IsOpen
                && (sourceVisual == null
                    || (!IsDescendantOf(sourceVisual, AccountSwitcherCard)
                        && (_accountSwitcherAnchor == null || !IsDescendantOf(sourceVisual, _accountSwitcherAnchor)))))
            {
                CloseAccountSwitcherPopup();
            }
        }

        private void OnRootKeyDownTunnel(object? sender, KeyEventArgs e)
        {
            if (_overlayDialogStack.Count > 0)
            {
                var topDialog = _overlayDialogStack[^1];
                if (e.Key == Key.Escape)
                {
                    CloseOverlayDialog(topDialog);
                    e.Handled = true;
                    return;
                }

                if (topDialog.DialogView.HandleShortcutKey(e))
                {
                    e.Handled = true;
                    return;
                }

                return;
            }

            if (_currentPage == ModernSubPage.NewsDetail
                && _newsDetailView?.HandleShortcutKey(e) == true)
            {
                e.Handled = true;
                return;
            }

            if (_currentPage == ModernSubPage.WorldStatus
                && _worldStatusView?.HandleShortcutKey(e) == true)
            {
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape)
            {
                if (ActivitiesPopup.IsOpen)
                {
                    CloseActivitiesPopup();
                    e.Handled = true;
                }

                if (AccountSwitcherPopup.IsOpen)
                {
                    CloseAccountSwitcherPopup();
                    e.Handled = true;
                }
                else if (!e.Handled && _currentPage == ModernSubPage.NewsDetail)
                {
                    if (_newsDetailView != null)
                        _newsDetailView.HandleBackNavigation();
                    else
                        ApplyActivePage(_newsDetailReturnPage);
                    e.Handled = true;
                }
                else if (!e.Handled && _currentPage == ModernSubPage.WorldStatus)
                {
                    if (_worldStatusView != null)
                        _worldStatusView.HandleBackNavigation();
                    else
                        ApplyActivePage(_worldStatusReturnPage);
                    e.Handled = true;
                }
                else if (!e.Handled
                         && _currentPage == ModernSubPage.Home
                         && Model?.IsModernAddingAccount == true
                         && Model.LoginCardTransitionerIndex == (int)MainWindowViewModel.LoginCard.MainPage
                         && Model.CancelModernAddAccountCommand.CanExecute(null))
                {
                    Model.CancelModernAddAccountCommand.Execute(null);
                    e.Handled = true;
                }
            }
        }

        private void CloseActivitiesPopup()
        {
            _activitiesCloseTimer.Stop();
            _activitiesPinnedByClick = false;
            _openActivitiesToolTips.Clear();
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
            if (Model == null || Model.IsLoggingIn)
                return;

            if (!Model.IsModernLoggedIn)
            {
                if (_currentPage is ModernSubPage.Settings or ModernSubPage.WorldStatus)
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
        }

        private void TitleWorldStatusButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (_currentPage == ModernSubPage.WorldStatus)
            {
                if (_worldStatusView != null)
                    _worldStatusView.HandleBackNavigation();
                else
                    ApplyActivePage(_worldStatusReturnPage);
                return;
            }

            _worldStatusReturnPage = _currentPage is ModernSubPage.News or ModernSubPage.NewsDetail or ModernSubPage.Inject
                ? _currentPage
                : ModernSubPage.Home;

            var view = EnsureWorldStatusView();
            view.ResetScrollPosition();
            Model?.WorldStatus.OpenOrRefreshIfStale();
            ApplyActivePage(ModernSubPage.WorldStatus);
            Dispatcher.UIThread.Post(() => WorldStatusModalGlass.InvalidateIfGeometryChanged(), DispatcherPriority.Render);
        }

        private void ModernWorldStatus_OnCloseRequested(object? sender, EventArgs e) => ApplyActivePage(_worldStatusReturnPage);

        private void SettingsNavButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (_currentPage == ModernSubPage.Settings)
            {
                ApplyActivePage(ModernSubPage.Home);
                return;
            }

            EnsureModernSettingsView().ReloadSettings();
            ApplyActivePage(ModernSubPage.Settings);
        }

        private void NoticeWidget_OnOptionsRequested(object? sender, EventArgs e)
        {
            var settings = EnsureModernSettingsView();
            settings.ReloadSettings();
            ApplyActivePage(ModernSubPage.Settings);
            settings.NavigateToNoticeSettings();
        }

        private void ModernSettings_OnSettingsSaved(object? sender, EventArgs e)
        {
            // 保存设置后保持在当前设置页，由外层即时刷新外观、主题与新闻源
            SettingsSaved?.Invoke(this, EventArgs.Empty);
        }

        private void ModernSettings_OnCloseRequested(object? sender, EventArgs e) => ApplyActivePage(ModernSubPage.Home);

        private void ModernSettings_OnCloseMainWindowGracefully(object? sender, EventArgs e) => CloseMainWindowGracefully?.Invoke(this, EventArgs.Empty);

        private void MinimizeButton_OnClick(object? sender, RoutedEventArgs e) => MinimizeRequested?.Invoke(this, EventArgs.Empty);

        private void MaximizeButton_OnClick(object? sender, RoutedEventArgs e) => MaximizeToggleRequested?.Invoke(this, EventArgs.Empty);

        private void CloseButton_OnClick(object? sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

        private void LoginStage_OnAccountSwitcherRequested(object? sender, Control anchor)
        {
            ToggleAccountSwitcherPopup(anchor);
        }

        private void AccountSwitcherButton_OnClick(object? sender, RoutedEventArgs e)
        {
            var anchor = sender as Control
                         ?? (Model?.IsModernLoggedIn == true ? ModernAccountSwitcherButton : LoginStageRoot.AccountSwitcherAnchor);
            ToggleAccountSwitcherPopup(anchor);
        }

        private void ToggleAccountSwitcherPopup(Control anchor)
        {
            if (Model?.AccountManager == null || !Model.CanSwitchAccount)
                return;

            CloseActivitiesPopup();

            if (AccountSwitcherPopup.IsOpen && ReferenceEquals(_accountSwitcherAnchor, anchor))
            {
                CloseAccountSwitcherPopup();
                return;
            }

            _accountSwitcherAnchor = anchor;
            AccountSwitcherContent.BindAccountManager(
                Model.AccountManager,
                currentLoggedInAccountId: Model.CurrentModernLoggedInAccountId,
                showAddAccount: Model.IsModernLoggedIn);
            AccountSwitcherPopup.PlacementTarget = anchor;

            // 大厅右上角头像向下右对齐展开；登录页底部链接向上居中展开
            if (ReferenceEquals(anchor, ModernAccountSwitcherButton))
            {
                AccountSwitcherPopup.Placement = PlacementMode.BottomEdgeAlignedRight;
                AccountSwitcherPopup.HorizontalOffset = 16;
                AccountSwitcherPopup.VerticalOffset = -2;
            }
            else
            {
                AccountSwitcherPopup.Placement = PlacementMode.Top;
                AccountSwitcherPopup.HorizontalOffset = 0;
                AccountSwitcherPopup.VerticalOffset = 20;
            }

            AccountSwitcherPopup.IsOpen = true;
        }

        private void CloseAccountSwitcherPopup()
        {
            AccountSwitcherContent.HideActiveRowFlyout();
            if (AccountSwitcherPopup.IsOpen)
                AccountSwitcherPopup.IsOpen = false;
            _accountSwitcherAnchor = null;
        }

        private void AccountSwitcherPopup_OnOpened(object? sender, EventArgs e)
        {
            Dispatcher.UIThread.Post(() => AccountSwitcherGlass.InvalidateIfGeometryChanged(), DispatcherPriority.Render);
        }

        private void AccountSwitcherPopup_OnClosed(object? sender, EventArgs e)
        {
            _accountSwitcherAnchor = null;
        }

        private void ModernAccountSwitcher_OnAccountSwitched(object? sender, XIVLauncher.Accounts.XivAccount account)
        {
            CloseAccountSwitcherPopup();
            Model?.ApplyAccount(account, saveAsCurrent: true);
        }

        private void ModernAccountSwitcher_OnPasswordPreferenceChanged(object? sender, XIVLauncher.Accounts.XivAccount account)
        {
            Model?.OnPasswordPreferenceChanged(account);
        }

        private void ModernAccountSwitcher_OnAccountRemoved(object? sender, XIVLauncher.Accounts.XivAccount removedAccount)
        {
            Model?.OnAccountRemoved(removedAccount);
            if (Model?.CanSwitchAccount != true)
                CloseAccountSwitcherPopup();
        }

        private void ModernAccountSwitcher_OnAddAccountRequested(object? sender, EventArgs e)
        {
            CloseAccountSwitcherPopup();
            Model?.BeginModernAddAccount();
        }

        private void ModernAccountSwitcher_OnRequestClose(object? sender, EventArgs e)
        {
            CloseAccountSwitcherPopup();
        }

        /// <summary>
        /// 在现代主窗口内部以毛玻璃模态浮层呈现消息弹窗（与设置页/登录卡共享壁纸虚化材质），支持多弹窗栈叠。
        /// </summary>
        public Task<DialogResult> ShowOverlayDialogAsync(CustomMessageBoxViewModel viewModel)
        {
            if (viewModel == null)
                throw new ArgumentNullException(nameof(viewModel));

            CloseActivitiesPopup();
            CloseAccountSwitcherPopup();

            var dialogView = new ModernMessageDialogView();
            dialogView.BindViewModel(viewModel);

            var glassPanel = new FrostedGlassPanel
            {
                CornerRadius = new CornerRadius(10),
                BorderWidth = 1,
                TopHighlightOpacity = 0.92,
                BackdropHost = BackgroundLayer,
                BorderBrush = _themeController.GlassBorderBrush,
                TintBrush = _themeController.DialogGlassTintBrush,
                Child = dialogView,
            };
            glassPanel[!FrostedGlassPanel.BackdropImageProperty] = new DynamicResourceExtension("ModernGlassBackdropImage");
            glassPanel[!FrostedGlassPanel.IsDarkThemeProperty] = new DynamicResourceExtension("ModernIsDarkTheme");

            var cardShell = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = Brushes.Transparent,
                HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center,
                Child = glassPanel,
            };
            KeyboardNavigation.SetTabNavigation(cardShell, KeyboardNavigationMode.Cycle);
            cardShell[!Border.BoxShadowProperty] = new DynamicResourceExtension("ModernDialogCardShadow");

            var tcs = new TaskCompletionSource<DialogResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entry = new OverlayDialogEntry(viewModel, dialogView, cardShell, glassPanel, tcs);

            EventHandler onCloseRequested = (_, _) => CloseOverlayDialog(entry);
            entry.CloseHandler = onCloseRequested;
            viewModel.RequestClose += onCloseRequested;
            dialogView.CloseRequested += onCloseRequested;

            // 若已有上层弹窗，柔和降明并暂时屏蔽其交互，确保焦点唯一落在栈顶弹窗
            if (_overlayDialogStack.Count > 0)
            {
                var previousTop = _overlayDialogStack[^1];
                previousTop.CardShell.IsHitTestVisible = false;
                ModernMotion.AnimateTo(
                    previousTop.CardShell,
                    targetOpacity: 0.55,
                    targetScale: 0.975,
                    duration: ModernMotion.MicroDuration,
                    easing: ModernEasingKind.MicroEase);
            }
            else
            {
                ModernDialogOverlayHost.IsVisible = true;
                ModernDialogOverlayHost.IsHitTestVisible = true;
                ModernMotion.CancelVisualAnimations(ModernDialogScrim);
                ModernDialogScrim.Opacity = 0.0;
                ModernMotion.AnimateTo(
                    ModernDialogScrim,
                    targetOpacity: 1.0,
                    duration: ModernMotion.SurfaceEnterDuration,
                    easing: ModernEasingKind.MicroEase);
            }

            _overlayDialogStack.Add(entry);
            ModernDialogStackPanel.Children.Add(cardShell);

            AppServices.Platform.PlaySystemSound(viewModel.Icon);

            ModernMotion.ShowSurface(
                cardShell,
                fromTranslateX: 0,
                fromTranslateY: 12,
                fromScale: 0.96,
                duration: ModernMotion.SurfaceEnterDuration);

            Dispatcher.UIThread.Post(() =>
            {
                if (!entry.IsClosed)
                {
                    glassPanel.InvalidateIfGeometryChanged();
                    dialogView.FocusDefaultButton();
                }
            }, DispatcherPriority.Input);

            return tcs.Task;
        }

        private void CloseOverlayDialog(OverlayDialogEntry entry)
        {
            if (entry.IsClosed)
                return;

            entry.IsClosed = true;
            _overlayDialogStack.Remove(entry);

            if (entry.CloseHandler != null)
            {
                entry.ViewModel.RequestClose -= entry.CloseHandler;
                entry.DialogView.CloseRequested -= entry.CloseHandler;
                entry.CloseHandler = null;
            }

            var result = entry.ViewModel.Result;
            entry.DialogView.UnbindViewModel();
            entry.ViewModel.Dispose();

            ModernMotion.HideSurface(
                entry.CardShell,
                toTranslateX: 0,
                toTranslateY: 8,
                toScale: 0.975,
                duration: ModernMotion.SurfaceExitDuration,
                collapseOnComplete: false,
                onCompleted: () => ModernDialogStackPanel.Children.Remove(entry.CardShell));

            if (_overlayDialogStack.Count == 0)
            {
                ModernDialogOverlayHost.IsHitTestVisible = false;
                ModernMotion.AnimateTo(
                    ModernDialogScrim,
                    targetOpacity: 0.0,
                    duration: ModernMotion.SurfaceExitDuration,
                    easing: ModernEasingKind.ExitEase,
                    onCompleted: () =>
                    {
                        if (_overlayDialogStack.Count == 0)
                            ModernDialogOverlayHost.IsVisible = false;
                    });
            }
            else
            {
                var nextTop = _overlayDialogStack[^1];
                nextTop.CardShell.IsHitTestVisible = true;
                ModernMotion.AnimateTo(
                    nextTop.CardShell,
                    targetOpacity: 1.0,
                    targetScale: 1.0,
                    duration: ModernMotion.MicroDuration,
                    easing: ModernEasingKind.AppleStandard);
                Dispatcher.UIThread.Post(() =>
                {
                    if (!nextTop.IsClosed)
                        nextTop.DialogView.FocusDefaultButton();
                }, DispatcherPriority.Input);
            }

            entry.Completion.TrySetResult(result);
        }

        private void DismissAllOverlayDialogsImmediate()
        {
            if (_overlayDialogStack.Count == 0)
                return;

            var snapshot = _overlayDialogStack.ToArray();
            _overlayDialogStack.Clear();

            foreach (var entry in snapshot)
            {
                if (entry.IsClosed)
                    continue;

                entry.IsClosed = true;
                if (entry.CloseHandler != null)
                {
                    entry.ViewModel.RequestClose -= entry.CloseHandler;
                    entry.DialogView.CloseRequested -= entry.CloseHandler;
                    entry.CloseHandler = null;
                }

                var result = entry.ViewModel.Result;
                entry.DialogView.UnbindViewModel();
                entry.ViewModel.Dispose();
                ModernMotion.CancelVisualAnimations(entry.CardShell);
                ModernDialogStackPanel.Children.Remove(entry.CardShell);
                entry.Completion.TrySetResult(result);
            }

            ModernMotion.CancelVisualAnimations(ModernDialogScrim);
            ModernDialogScrim.Opacity = 0.0;
            ModernDialogOverlayHost.IsVisible = false;
            ModernDialogOverlayHost.IsHitTestVisible = false;
        }
    }
}
