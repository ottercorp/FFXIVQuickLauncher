#nullable enable

using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Serilog;
using XIVLauncher.Common.Game;
using XIVLauncher.Windows.ViewModel;
using XIVLauncher.Xaml;

namespace XIVLauncher.Avalonia.Views
{
    public partial class MainWindow : Window
    {
        private const int VK_SHIFT = 0x10;
        private const int VK_CONTROL = 0x11;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private bool _everShown;
        private bool _positionRestored;

        public MainWindowViewModel? Model => DataContext as MainWindowViewModel;

        public MainWindow()
        {
            InitializeComponent();

            var viewModel = new MainWindowViewModel();
            DataContext = viewModel;

            Opened += OnWindowOpened;
            Closing += OnWindowClosing;
            Closed += (_, _) => viewModel.OnWindowClosed();

            viewModel.ActivateRequested += () => Dispatcher.UIThread.Invoke(() =>
            {
                Show();
                Activate();
                Focus();
                _everShown = true;
            });

            viewModel.HideRequested += () => Dispatcher.UIThread.Invoke(Hide);

            viewModel.SettingsReloadRequested += () => Dispatcher.UIThread.Invoke(ReloadSettings);
        }

        public void Initialize(bool startInInjectMode = false)
        {
            var isShiftHeld = false;
            var isControlHeld = false;

            if (OperatingSystem.IsWindows())
            {
                isShiftHeld = (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;
                isControlHeld = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
            }

            if (Model != null)
            {
                _ = Model.InitializeAsync(isShiftHeld, isControlHeld, startInInjectMode);
            }
        }

        private void ReloadSettings()
        {
            SettingsControl.ReloadSettings();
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
                var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
                if (handle != IntPtr.Zero)
                {
                    PreserveWindowPosition.RestorePosition(handle, Model?.GetSavedWindowPlacement());
                }

                Width = 684;
                Height = 336;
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

            try
            {
                var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
                if (handle != IntPtr.Zero)
                {
                    Model.SaveWindowPlacement(PreserveWindowPosition.SaveWindowPosition(handle));
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Couldn't save window position");
            }
        }

        private void OpenSettingsButton_OnClick(object? sender, RoutedEventArgs e)
        {
            SettingsControl.ReloadSettings();
            MainPageCarousel.SelectedIndex = 1;
        }

        private void SettingsControl_OnSettingsDismissed(object? sender, EventArgs e)
        {
            MainPageCarousel.SelectedIndex = 0;

            if (Model != null)
            {
                _ = Model.News.LoadHeadlinesAsync();
            }
        }

        private void SettingsControl_OnCloseMainWindowGracefully(object? sender, EventArgs e)
        {
            Close();
        }

        private void AccountSwitcherButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (Model?.AccountManager == null)
                return;

            var switcher = new AccountSwitcherWindow(Model.AccountManager);

            var anchor = AccountSwitcherButton.PointToScreen(new Point(0, 0));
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
