#nullable enable

using System;
using Avalonia.Controls;
using Avalonia.Threading;
using Serilog;
using XIVLauncher.Windows.ViewModel;
using XIVLauncher.Xaml;

namespace XIVLauncher.Avalonia.Views
{
    public partial class MainWindow : Window
    {
        private bool _everShown;

        public MainWindowViewModel? Model => DataContext as MainWindowViewModel;

        public MainWindow()
        {
            InitializeComponent();

            var viewModel = new MainWindowViewModel();
            DataContext = viewModel;

            Closed += (_, _) => viewModel.OnWindowClosed();
            Closing += OnWindowClosing;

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

        public void Initialize()
        {
            var isShiftHeld = false;
            var isControlHeld = false;

            if (Model != null)
                _ = Model.InitializeAsync(isShiftHeld, isControlHeld);
        }

        private void ReloadSettings()
        {
            // Stub: Wave A3 wires SettingsControl.ReloadSettings() here.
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
    }
}
