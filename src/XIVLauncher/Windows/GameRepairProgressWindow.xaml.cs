using System.ComponentModel;
using System.Windows;
using XIVLauncher.Common.Game.Patch;
using XIVLauncher.Services;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Windows
{
    /// <summary>
    ///     Interaction logic for GameRepairProgressWindow.xaml
    /// </summary>
    public partial class GameRepairProgressWindow : Window
    {
        private GameRepairProgressWindowViewModel ViewModel => DataContext as GameRepairProgressWindowViewModel;

        public GameRepairProgressWindow(PatchVerifier verify)
        {
            InitializeComponent();

            var viewModel = new GameRepairProgressWindowViewModel(verify, AppServices.IsInitialized ? AppServices.Dispatcher : null);
            DataContext = viewModel;

            IsVisibleChanged += (_, _) =>
            {
                if (IsVisible)
                    viewModel.StartMonitoring();
                else
                    viewModel.StopMonitoring();
            };
            Closed += (_, _) => viewModel.Dispose();
        }

        private void GameRepairProgressWindow_OnClosing(object sender, CancelEventArgs e)
        {
            if (ViewModel != null && !ViewModel.CanClose)
            {
                e.Cancel = true;
                ViewModel.TryCancel();
            }
        }
    }
}
