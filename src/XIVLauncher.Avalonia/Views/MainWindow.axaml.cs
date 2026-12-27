#nullable enable

using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Serilog;
using XIVLauncher.Avalonia.Services;
using XIVLauncher.Services;
using XIVLauncher.Windows.ViewModel;
using XIVLauncher.Xaml;

namespace XIVLauncher.Avalonia.Views
{
    public partial class MainWindow : Window
    {
        private const double ClassicWidth = 684;
        private const double ClassicHeight = 336;

        // 现代主题参考原版 1440x872 比例，默认采用 1200x726 并按当前屏幕工作区自动贴合
        private const double ModernTargetWidth = 1200;
        private const double ModernTargetHeight = 726;
        private const double ModernMinWidth = 960;
        private const double ModernMinHeight = 580;

        private static readonly IBrush ClassicRootBg = new SolidColorBrush(Color.Parse("#FF303030"));
        private static readonly IBrush ModernDarkRootBg = new SolidColorBrush(Color.Parse("#FF0E0E0E"));
        private static readonly IBrush ModernLightRootBg = new SolidColorBrush(Color.Parse("#FFFFFFFF"));

        private readonly DispatcherTimer _modernWindowSizeSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(750) };
        private (double Width, double Height)? _pendingModernWindowSize;
        private bool _everShown;
        private bool _positionRestored;
        private bool? _appliedModernStyle;
        private AccountSwitcherWindow? _activeAccountSwitcher;

        private ClassicLauncherView? _classicView;
        private ModernLauncherView? _modernView;

        public MainWindowViewModel? Model => DataContext as MainWindowViewModel;

        /// <summary>
        /// 当前主窗口是否处于可见的现代模式，可直接承载内嵌毛玻璃模态消息弹窗。
        /// </summary>
        public bool CanHostModernOverlayDialog =>
            _modernView != null
            && IsVisible
            && WindowState != WindowState.Minimized
            && ModernWindowTheme.IsModernActive();

        /// <summary>
        /// 在现代模式主窗口内嵌展示毛玻璃模态消息弹窗。
        /// </summary>
        public Task<DialogResult> ShowModernOverlayDialogAsync(CustomMessageBoxViewModel viewModel)
        {
            if (_modernView == null)
                throw new InvalidOperationException("ModernLauncherView is not attached.");

            return _modernView.ShowOverlayDialogAsync(viewModel);
        }

        public MainWindow()
        {
            InitializeComponent();

            if (OperatingSystem.IsWindows())
            {
                global::Avalonia.Media.TextOptions.SetTextOptions(this, new global::Avalonia.Media.TextOptions
                {
                    TextRenderingMode = TextRenderingMode.Antialias,
                    TextHintingMode = TextHintingMode.Light,
                    BaselinePixelAlignment = BaselinePixelAlignment.Aligned,
                });
            }

            var viewModel = new MainWindowViewModel();
            DataContext = viewModel;

            Opened += OnWindowOpened;
            Closing += OnWindowClosing;
            Closed += (_, _) =>
            {
                _modernWindowSizeSaveTimer.Stop();
                DetachCurrentUiView();
                viewModel.OnWindowClosed();
            };
            PropertyChanged += OnWindowPropertyChanged;
            SizeChanged += OnWindowSizeChanged;
            _modernWindowSizeSaveTimer.Tick += OnModernWindowSizeSaveTimerTick;

            viewModel.ActivateRequested += () => Dispatcher.UIThread.Invoke(() =>
            {
                Show();
                Activate();
                Focus();
                _everShown = true;
                viewModel.News.SetHostVisible(WindowState != WindowState.Minimized);
            });

            viewModel.HideRequested += () => Dispatcher.UIThread.Invoke(() =>
            {
                viewModel.News.SetHostVisible(false);
                Hide();
            });

            viewModel.SettingsReloadRequested += () => Dispatcher.UIThread.Invoke(ReloadSettings);

            viewModel.UiAppearanceChanged += () => Dispatcher.UIThread.Invoke(() =>
            {
                ApplyUiStyle(viewModel.IsModernUi, forceResizeAndCenter: false);
            });

            // 窗口构造阶段先同步边框与当前激活的唯一视图树，避免显示时闪烁与双树内存开销
            ApplyUiStyle(viewModel.IsModernUi, forceResizeAndCenter: false);
        }

        public void Initialize(bool startInInjectMode = false)
        {
            var isShiftHeld = AppServices.Platform.IsShiftKeyPressed();
            var isControlHeld = AppServices.Platform.IsControlKeyPressed();

            if (Model != null)
            {
                _ = Model.InitializeAsync(isShiftHeld, isControlHeld, startInInjectMode);
            }
        }

        private void EnsureActiveUiView(bool isModern)
        {
            if (isModern)
            {
                if (_classicView != null)
                {
                    _classicView.AccountSwitcherRequested -= ClassicView_OnAccountSwitcherRequested;
                    _classicView.SettingsDismissed -= ClassicView_OnSettingsDismissed;
                    _classicView.CloseMainWindowGracefully -= View_OnCloseMainWindowGracefully;
                    _classicView = null;
                }

                if (_modernView == null)
                {
                    var modern = new ModernLauncherView();
                    modern.WindowDragRequested += ModernView_OnWindowDragRequested;
                    modern.MinimizeRequested += ModernView_OnMinimizeRequested;
                    modern.MaximizeToggleRequested += ModernView_OnMaximizeToggleRequested;
                    modern.CloseRequested += ModernView_OnCloseRequested;
                    modern.SettingsDismissed += ModernView_OnSettingsDismissed;
                    modern.CloseMainWindowGracefully += View_OnCloseMainWindowGracefully;
                    _modernView = modern;
                    UiRootHost.Content = modern;
                    modern.UpdateMaximizeIcon(WindowState == WindowState.Maximized);
                }
            }
            else
            {
                if (_modernView != null)
                {
                    _modernView.ReleaseWallpaperVisuals();
                    _modernView.WindowDragRequested -= ModernView_OnWindowDragRequested;
                    _modernView.MinimizeRequested -= ModernView_OnMinimizeRequested;
                    _modernView.MaximizeToggleRequested -= ModernView_OnMaximizeToggleRequested;
                    _modernView.CloseRequested -= ModernView_OnCloseRequested;
                    _modernView.SettingsDismissed -= ModernView_OnSettingsDismissed;
                    _modernView.CloseMainWindowGracefully -= View_OnCloseMainWindowGracefully;
                    _modernView = null;
                }

                if (_classicView == null)
                {
                    var classic = new ClassicLauncherView();
                    classic.AccountSwitcherRequested += ClassicView_OnAccountSwitcherRequested;
                    classic.SettingsDismissed += ClassicView_OnSettingsDismissed;
                    classic.CloseMainWindowGracefully += View_OnCloseMainWindowGracefully;
                    _classicView = classic;
                    UiRootHost.Content = classic;
                }
            }
        }

        private void DetachCurrentUiView()
        {
            if (_modernView != null)
            {
                _modernView.ReleaseWallpaperVisuals();
                _modernView = null;
            }

            _classicView = null;
            UiRootHost.Content = null;
        }

        private void ReloadSettings()
        {
            _classicView?.ReloadSettings();
            _modernView?.ReloadSettings();
            Model?.RefreshUiAppearanceFromSettings();
        }

        private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == IsVisibleProperty)
            {
                Model?.News.SetHostVisible(IsVisible && WindowState != WindowState.Minimized);
            }
            else if (e.Property == WindowStateProperty)
            {
                Model?.News.SetHostVisible(IsVisible && WindowState != WindowState.Minimized);
                _modernView?.UpdateMaximizeIcon(WindowState == WindowState.Maximized);
                ScheduleMacTrafficLightsLayout();

                if (WindowState == WindowState.Normal)
                {
                    if (_positionRestored && Model?.IsModernUi == true)
                        ScheduleModernWindowSizeSave();
                }
                else
                {
                    _modernWindowSizeSaveTimer.Stop();
                    PersistPendingModernWindowSize();
                }
            }
        }

        private void OnWindowSizeChanged(object? sender, SizeChangedEventArgs e)
        {
            ScheduleMacTrafficLightsLayout();

            if (!_positionRestored || Model?.IsModernUi != true || WindowState != WindowState.Normal)
                return;

            _pendingModernWindowSize = (Width, Height);
            ScheduleModernWindowSizeSave();
        }

        private void ScheduleModernWindowSizeSave()
        {
            _modernWindowSizeSaveTimer.Stop();
            _modernWindowSizeSaveTimer.Start();
        }

        private void OnModernWindowSizeSaveTimerTick(object? sender, EventArgs e)
        {
            _modernWindowSizeSaveTimer.Stop();
            PersistPendingModernWindowSize();
        }

        private void PersistPendingModernWindowSize()
        {
            if (_pendingModernWindowSize is not { } size || Model == null)
                return;

            Model.SaveModernWindowSize((int)Math.Round(size.Width), (int)Math.Round(size.Height));
            _pendingModernWindowSize = null;
        }

        private void OnWindowOpened(object? sender, EventArgs e)
        {
            _everShown = true;
            ScheduleMacTrafficLightsLayout();

            _classicView?.SyncLoginCardIndex();

            if (_positionRestored)
                return;

            _positionRestored = true;

            try
            {
                var isModern = Model?.IsModernUi == true;
                if (isModern)
                {
                    ApplyUiStyle(isModern: true, forceResizeAndCenter: true);
                }
                else
                {
                    var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
                    if (handle != IntPtr.Zero)
                    {
                        PreserveWindowPosition.RestorePosition(handle, Model?.GetSavedWindowPlacement());
                    }

                    Width = ClassicWidth;
                    Height = ClassicHeight;
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Couldn't restore window position");
            }
        }

        private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
        {
            if (Model != null && !Model.CanClose())
            {
                e.Cancel = true;
                return;
            }

            if (!_everShown || Model == null)
                return;

            if (Model.IsModernUi)
            {
                _modernWindowSizeSaveTimer.Stop();
                if (WindowState == WindowState.Normal)
                {
                    _pendingModernWindowSize = (Width, Height);
                    PersistPendingModernWindowSize();
                }
                else
                {
                    _pendingModernWindowSize = null;
                }
                return;
            }

            try
            {
                var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
                if (handle != IntPtr.Zero && PreserveWindowPosition.SaveWindowPosition(handle) is { } placement)
                {
                    Model.SaveWindowPlacement(placement);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Couldn't save window position");
            }
        }

        /// <summary>
        /// 同步传统/现代风格的唯一激活视图树、窗口边框、可缩放性与自适应尺寸。
        /// </summary>
        private void ApplyUiStyle(bool isModern, bool forceResizeAndCenter)
        {
            var styleChanged = _appliedModernStyle != isModern;
            if (styleChanged && !isModern && _appliedModernStyle == true)
            {
                _modernWindowSizeSaveTimer.Stop();
                if (WindowState == WindowState.Normal)
                    _pendingModernWindowSize = (Width, Height);
                PersistPendingModernWindowSize();
            }

            EnsureActiveUiView(isModern);
            if (isModern)
            {
                _modernView?.RefreshThemeVisuals();
            }

            _appliedModernStyle = isModern;

            // 仅切换壁纸或明暗配色时，只更新背景底色，不改动用户当前窗口位置与大小
            if (!styleChanged && !forceResizeAndCenter)
            {
                if (isModern)
                    Background = Model?.IsModernDarkTheme == false ? ModernLightRootBg : ModernDarkRootBg;
                return;
            }

            if (isModern)
            {
                if (OperatingSystem.IsMacOS())
                {
                    WindowDecorations = global::Avalonia.Controls.WindowDecorations.Full;
                    ExtendClientAreaToDecorationsHint = true;
                }
                else
                {
                    WindowDecorations = global::Avalonia.Controls.WindowDecorations.BorderOnly;
                    ExtendClientAreaToDecorationsHint = OperatingSystem.IsWindows();
                }

                Win32Properties.SetWindowCornerPreference(this, Win32Properties.WindowCornerPreference.Round);
                CanResize = true;
                Background = Model?.IsModernDarkTheme == false ? ModernLightRootBg : ModernDarkRootBg;

                var (defaultWidth, defaultHeight, minWidth, minHeight, maxWidth, maxHeight) = CalculateModernWindowBounds();
                if (WindowState == WindowState.Maximized)
                    WindowState = WindowState.Normal;

                var savedSize = Model?.GetSavedModernWindowSize();
                var width = Math.Clamp(savedSize?.Width ?? defaultWidth, minWidth, maxWidth);
                var height = Math.Clamp(savedSize?.Height ?? defaultHeight, minHeight, maxHeight);

                MinWidth = minWidth;
                MinHeight = minHeight;
                Width = width;
                Height = height;

                if (_everShown)
                    CenterWindowOnCurrentScreen(width, height);
            }
            else
            {
                if (WindowState != WindowState.Normal)
                    WindowState = WindowState.Normal;

                WindowDecorations = global::Avalonia.Controls.WindowDecorations.Full;
                ExtendClientAreaToDecorationsHint = false;
                Win32Properties.SetWindowCornerPreference(this, Win32Properties.WindowCornerPreference.Default);
                CanResize = false;
                MinWidth = ClassicWidth;
                MinHeight = ClassicHeight;
                Width = ClassicWidth;
                Height = ClassicHeight;
                Background = ClassicRootBg;

                if (_everShown)
                    CenterWindowOnCurrentScreen(ClassicWidth, ClassicHeight);
            }

            if (OperatingSystem.IsMacOS() && _everShown)
                ScheduleMacTrafficLightsLayout();
        }

        private bool _macTrafficLightsPostPending;

        private void ScheduleMacTrafficLightsLayout()
        {
            if (!OperatingSystem.IsMacOS())
                return;

            ApplyMacTrafficLightsLayout();

            if (_macTrafficLightsPostPending)
                return;

            _macTrafficLightsPostPending = true;
            Dispatcher.UIThread.Post(() =>
            {
                _macTrafficLightsPostPending = false;
                ApplyMacTrafficLightsLayout();
            }, DispatcherPriority.Background);
        }

        private void ApplyMacTrafficLightsLayout()
        {
            if (!OperatingSystem.IsMacOS())
                return;

            try
            {
                var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
                if (handle == IntPtr.Zero)
                    return;

                if (_appliedModernStyle == true)
                    MacWindowTrafficLights.Apply(handle);
                else
                    MacWindowTrafficLights.Restore(handle);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Couldn't reposition macOS window buttons");
            }
        }

        private (double Width, double Height, double MinWidth, double MinHeight, double MaxWidth, double MaxHeight) CalculateModernWindowBounds()
        {
            var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            if (screen == null)
                return (ModernTargetWidth, ModernTargetHeight, ModernMinWidth, ModernMinHeight, double.MaxValue, double.MaxValue);

            var scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;
            var logicalWorkWidth = Math.Max(320, Math.Floor(screen.WorkingArea.Width / scaling));
            var logicalWorkHeight = Math.Max(240, Math.Floor(screen.WorkingArea.Height / scaling));
            var maxWorkWidth = logicalWorkWidth * 0.90;
            var maxWorkHeight = logicalWorkHeight * 0.90;

            var scale = Math.Min(1.0, Math.Min(maxWorkWidth / ModernTargetWidth, maxWorkHeight / ModernTargetHeight));
            var width = Math.Max(ModernMinWidth, Math.Round(ModernTargetWidth * scale));
            var height = Math.Max(ModernMinHeight, Math.Round(ModernTargetHeight * scale));

            var maxAllowedWidth = Math.Min(logicalWorkWidth, Math.Max(800, maxWorkWidth));
            var maxAllowedHeight = Math.Min(logicalWorkHeight, Math.Max(500, maxWorkHeight));
            width = Math.Min(width, maxAllowedWidth);
            height = Math.Min(height, maxAllowedHeight);

            var minWidth = Math.Min(ModernMinWidth, Math.Min(width, Math.Floor(maxWorkWidth)));
            var minHeight = Math.Min(ModernMinHeight, Math.Min(height, Math.Floor(maxWorkHeight)));
            return (width, height, minWidth, minHeight, logicalWorkWidth, logicalWorkHeight);
        }

        private void CenterWindowOnCurrentScreen(double logicalWidth, double logicalHeight)
        {
            var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            if (screen == null)
                return;

            var scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;
            var pixelWidth = (int)Math.Round(logicalWidth * scaling);
            var pixelHeight = (int)Math.Round(logicalHeight * scaling);

            var x = screen.WorkingArea.X + Math.Max(0, (screen.WorkingArea.Width - pixelWidth) / 2);
            var y = screen.WorkingArea.Y + Math.Max(0, (screen.WorkingArea.Height - pixelHeight) / 2);
            Position = new PixelPoint(x, y);
        }

        private void ClassicView_OnSettingsDismissed(object? sender, bool reloadHeadlines)
        {
            _classicView?.ShowHomePage();

            if (Model != null)
            {
                Model.RefreshUiAppearanceFromSettings();
                if (reloadHeadlines)
                    _ = Model.News.LoadHeadlinesAsync();
            }
        }

        private void ModernView_OnSettingsDismissed(object? sender, EventArgs e)
        {
            var reloadHeadlines = _modernView?.LastSettingsSaveChangedHeadlinesSource == true;
            _modernView?.ShowHomePage();

            if (Model != null)
            {
                Model.RefreshUiAppearanceFromSettings();
                if (Model.IsModernUi)
                    _modernView?.RefreshThemeVisuals();
                if (reloadHeadlines)
                    _ = Model.News.LoadHeadlinesAsync();
            }
        }

        private void View_OnCloseMainWindowGracefully(object? sender, EventArgs e)
        {
            Close();
        }

        private void ClassicView_OnAccountSwitcherRequested(object? sender, Control anchorControl)
        {
            OpenAccountSwitcherAt(anchorControl);
        }

        private void OpenAccountSwitcherAt(Control anchorControl)
        {
            if (Model?.AccountManager == null || !Model.CanSwitchAccount)
                return;

            if (_activeAccountSwitcher != null)
            {
                _activeAccountSwitcher.Close();
                _activeAccountSwitcher = null;
            }

            var switcher = new AccountSwitcherWindow(Model.AccountManager);
            _activeAccountSwitcher = switcher;
            switcher.Closed += (_, _) =>
            {
                if (ReferenceEquals(_activeAccountSwitcher, switcher))
                    _activeAccountSwitcher = null;
            };

            var anchor = anchorControl.PointToScreen(new Point(0, 0));
            var scaling = RenderScaling > 0 ? RenderScaling : 1.0;
            var offset = (int)Math.Round(15 * scaling);

            switcher.WindowStartupLocation = WindowStartupLocation.Manual;
            switcher.Position = new PixelPoint(
                Math.Max(0, anchor.X - offset),
                Math.Max(0, anchor.Y - offset));

            switcher.OnAccountSwitchedEventHandler += (_, account) =>
            {
                Model.ApplyAccount(account, saveAsCurrent: true);
            };
            switcher.AccountRemoved += (_, removedAccount) =>
            {
                Model.OnAccountRemoved(removedAccount);
            };

            switcher.Show(this);
        }

        private void ModernView_OnWindowDragRequested(object? sender, PointerPressedEventArgs e)
        {
            if (WindowState == WindowState.Maximized)
                WindowState = WindowState.Normal;

            BeginMoveDrag(e);
        }

        private void ModernView_OnMinimizeRequested(object? sender, EventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void ModernView_OnMaximizeToggleRequested(object? sender, EventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
        }

        private void ModernView_OnCloseRequested(object? sender, EventArgs e)
        {
            Close();
        }
    }
}
