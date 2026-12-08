using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Serilog;
using XIVLauncher.Windows.ViewModel;
using XIVLauncher.Xaml;

namespace XIVLauncher.Windows
{
    /// <summary>
    ///     Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private bool _everShown;

        public MainWindowViewModel Model => DataContext as MainWindowViewModel;

        public MainWindow()
        {
            InitializeComponent();

            DataContext = new MainWindowViewModel();

            Closed += (_, _) => Model.OnWindowClosed();

            Model.ActivateRequested += () => Dispatcher.Invoke(() =>
            {
                Show();
                Activate();
                Focus();
                _everShown = true;
            });

            Model.HideRequested += () => Dispatcher.Invoke(Hide);

            Model.SettingsReloadRequested += () => Dispatcher.Invoke(() => SettingsControl.ReloadSettings());
        }

        public void Initialize()
        {
            var modifiers = Keyboard.Modifiers;
            var isShiftHeld = modifiers.HasFlag(ModifierKeys.Shift);
            var isControlHeld = modifiers.HasFlag(ModifierKeys.Control);

            _ = Model.InitializeAsync(isShiftHeld, isControlHeld);
        }

        private void AccountSwitcherButton_OnClick(object sender, RoutedEventArgs e)
        {
            var switcher = new AccountSwitcher(Model.AccountManager);

            var locationFromScreen = AccountSwitcherButton.PointToScreen(new Point(0, 0));
            var source = PresentationSource.FromVisual(this);

            if (source != null)
            {
                var targetPoints = source.CompositionTarget!.TransformFromDevice.Transform(locationFromScreen);

                switcher.WindowStartupLocation = WindowStartupLocation.Manual;
                switcher.Left = targetPoints.X - 15;
                switcher.Top = targetPoints.Y - 15;
            }

            switcher.OnAccountSwitchedEventHandler += (_, account) => Model.ApplyAccount(account, saveAsCurrent: true);

            switcher.Show();
        }

        private void SettingsControl_OnSettingsDismissed(object sender, EventArgs e)
        {
            _ = Model.News.LoadHeadlinesAsync();
        }

        private void SettingsControl_OnCloseMainWindowGracefully(object sender, EventArgs e)
        {
            Close();
        }

        private void MainWindow_OnClosing(object sender, CancelEventArgs e)
        {
            if (!Model.CanClose())
            {
                e.Cancel = true;
                return;
            }

            if (!_everShown)
                return;

            try
            {
                Model.SaveWindowPlacement(PreserveWindowPosition.SaveWindowPosition(this));
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Couldn't save window position");
            }
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            try
            {
                PreserveWindowPosition.RestorePosition(this, Model?.GetSavedWindowPlacement());

                // Restore the size of the window to what we expect it to be
                // There's no better way to do it that doesn't make me wanna off myself
                Width = 700;
                Height = 376;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Couldn't restore window position");
            }
        }
    }
}
