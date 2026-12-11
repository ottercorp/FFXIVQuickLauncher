#nullable enable

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Serilog;
using XIVLauncher.Common.Game;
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

        private readonly SettingsControl _settingsControl;
        private bool _everShown;
        private bool _positionRestored;
        private bool? _appliedModernStyle;

        public MainWindowViewModel? Model => DataContext as MainWindowViewModel;

        public MainWindow()
        {
            InitializeComponent();

            _settingsControl = new SettingsControl();
            _settingsControl.SettingsDismissed += SettingsControl_OnSettingsDismissed;
            _settingsControl.CloseMainWindowGracefully += SettingsControl_OnCloseMainWindowGracefully;

            var viewModel = new MainWindowViewModel();
            DataContext = viewModel;

            Opened += OnWindowOpened;
            Closing += OnWindowClosing;
            Closed += (_, _) => viewModel.OnWindowClosed();
            PropertyChanged += OnWindowPropertyChanged;

            viewModel.ActivateRequested += () => Dispatcher.UIThread.Invoke(() =>
            {
                Show();
                Activate();
                Focus();
                _everShown = true;
            });

            viewModel.HideRequested += () => Dispatcher.UIThread.Invoke(Hide);

            viewModel.SettingsReloadRequested += () => Dispatcher.UIThread.Invoke(ReloadSettings);

            viewModel.UiAppearanceChanged += () => Dispatcher.UIThread.Invoke(() =>
            {
                ApplyUiStyle(viewModel.IsModernUi, forceResizeAndCenter: false);
            });

            // 窗口构造阶段先同步边框与设置宿主，避免显示时闪烁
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

        private void ReloadSettings()
        {
            _settingsControl.ReloadSettings();
            Model?.RefreshUiAppearanceFromSettings();
        }

        private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == WindowStateProperty)
            {
                ModernView.UpdateMaximizeIcon(WindowState == WindowState.Maximized);
            }
        }

        private void OnWindowOpened(object? sender, EventArgs e)
        {
            _everShown = true;

            if (Model != null && LoginCardCarousel.SelectedIndex != Model.LoginCardTransitionerIndex)
            {
                LoginCardCarousel.SelectedIndex = Model.LoginCardTransitionerIndex;
            }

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

            // 仅在传统模式下保存原有窗口位置，避免现代模式大窗口覆盖传统模式的固定尺寸记录
            if (Model.IsModernUi)
                return;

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
        /// 统一挂载设置控件并同步传统/现代风格的窗口边框、可缩放性与自适应尺寸。
        /// </summary>
        private void ApplyUiStyle(bool isModern, bool forceResizeAndCenter)
        {
            AttachSettingsControlToActiveHost(isModern);
            ModernView.RefreshThemeVisuals();

            var styleChanged = _appliedModernStyle != isModern;
            _appliedModernStyle = isModern;

            // 仅切换壁纸或明暗配色时，只更新背景底色，不改动用户当前窗口位置与大小
            if (!styleChanged && !forceResizeAndCenter)
            {
                if (isModern)
                    Background = Brush.Parse(Model?.IsModernDarkTheme == false ? "#FFFFFFFF" : "#FF0E0E0E");
                return;
            }

            if (isModern)
            {
                WindowDecorations = global::Avalonia.Controls.WindowDecorations.None;
                CanResize = true;
                MinWidth = ModernMinWidth;
                MinHeight = ModernMinHeight;
                Background = Brush.Parse(Model?.IsModernDarkTheme == false ? "#FFFFFFFF" : "#FF0E0E0E");

                var (width, height) = CalculateModernWindowSize();
                if (WindowState == WindowState.Maximized)
                    WindowState = WindowState.Normal;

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
                CanResize = false;
                MinWidth = ClassicWidth;
                MinHeight = ClassicHeight;
                Width = ClassicWidth;
                Height = ClassicHeight;
                Background = Brush.Parse("#FF303030");

                if (_everShown)
                    CenterWindowOnCurrentScreen(ClassicWidth, ClassicHeight);
            }
        }

        private void AttachSettingsControlToActiveHost(bool isModern)
        {
            if (isModern)
            {
                if (ReferenceEquals(ClassicSettingsHost.Content, _settingsControl))
                    ClassicSettingsHost.Content = null;

                ModernView.AttachSettingsControl(_settingsControl);
            }
            else
            {
                ModernView.AttachSettingsControl(null);

                if (!ReferenceEquals(ClassicSettingsHost.Content, _settingsControl))
                    ClassicSettingsHost.Content = _settingsControl;
            }
        }

        private (double Width, double Height) CalculateModernWindowSize()
        {
            var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            if (screen == null)
                return (ModernTargetWidth, ModernTargetHeight);

            var scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;
            var maxWorkWidth = screen.WorkingArea.Width / scaling * 0.90;
            var maxWorkHeight = screen.WorkingArea.Height / scaling * 0.90;

            var scale = Math.Min(1.0, Math.Min(maxWorkWidth / ModernTargetWidth, maxWorkHeight / ModernTargetHeight));
            var width = Math.Max(ModernMinWidth, Math.Round(ModernTargetWidth * scale));
            var height = Math.Max(ModernMinHeight, Math.Round(ModernTargetHeight * scale));

            // 极小分辨率兜底，防止窗口超出工作区
            width = Math.Min(width, Math.Max(800, maxWorkWidth));
            height = Math.Min(height, Math.Max(500, maxWorkHeight));
            return (width, height);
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

        private void OpenSettingsButton_OnClick(object? sender, RoutedEventArgs e)
        {
            _settingsControl.ReloadSettings();
            MainPageCarousel.SelectedIndex = 1;
        }

        private void SettingsControl_OnSettingsDismissed(object? sender, EventArgs e)
        {
            MainPageCarousel.SelectedIndex = 0;
            ModernView.ShowHomePage();

            if (Model != null)
            {
                Model.RefreshUiAppearanceFromSettings();
                _ = Model.News.LoadHeadlinesAsync();
            }
        }

        private void SettingsControl_OnCloseMainWindowGracefully(object? sender, EventArgs e)
        {
            Close();
        }

        private void AccountSwitcherButton_OnClick(object? sender, RoutedEventArgs e)
        {
            OpenAccountSwitcherAt(AccountSwitcherButton);
        }

        private void ModernView_OnAccountSwitcherRequested(object? sender, Control anchorControl)
        {
            OpenAccountSwitcherAt(anchorControl);
        }

        private void OpenAccountSwitcherAt(Control anchorControl)
        {
            if (Model?.AccountManager == null)
                return;

            var switcher = new AccountSwitcherWindow(Model.AccountManager);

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

        private void ModernView_OnOpenSettingsRequested(object? sender, EventArgs e)
        {
            _settingsControl.ReloadSettings();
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

        private void NewsListBox_OnTapped(object? sender, TappedEventArgs e)
        {
            var itemContainer = FindAncestor<ListBoxItem>(e.Source as Visual);
            if (itemContainer?.DataContext is not News newsItem)
                return;

            if (Model?.News.OpenNewsCommand.CanExecute(newsItem) == true)
            {
                Model.News.OpenNewsCommand.Execute(newsItem);
            }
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
