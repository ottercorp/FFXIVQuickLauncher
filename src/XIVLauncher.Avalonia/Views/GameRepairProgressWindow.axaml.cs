#nullable enable

using Avalonia;
using Avalonia.Controls;
using XIVLauncher.Common.Game.Patch;
using XIVLauncher.Services;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    public partial class GameRepairProgressWindow : Window
    {
        private GameRepairProgressWindowViewModel? ViewModel => DataContext as GameRepairProgressWindowViewModel;

        public GameRepairProgressWindow()
        {
            InitializeComponent();
        }

        public GameRepairProgressWindow(PatchVerifier verify)
            : this()
        {
            var viewModel = new GameRepairProgressWindowViewModel(verify, AppServices.IsInitialized ? AppServices.Dispatcher : null);
            DataContext = viewModel;

            PropertyChanged += (_, args) =>
            {
                if (args.Property == IsVisibleProperty)
                {
                    if (IsVisible)
                        viewModel.StartMonitoring();
                    else
                        viewModel.StopMonitoring();
                }
            };

            Closing += OnWindowClosing;
            Closed += (_, _) => viewModel.Dispose();
        }

        private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
        {
            if (ViewModel != null && !ViewModel.CanClose)
            {
                e.Cancel = true;
                ViewModel.TryCancel();
            }
        }
    }
}
