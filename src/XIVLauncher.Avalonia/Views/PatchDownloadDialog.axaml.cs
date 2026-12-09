#nullable enable

using Avalonia;
using Avalonia.Controls;
using XIVLauncher.Common.Game.Patch;
using XIVLauncher.Services;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    public partial class PatchDownloadDialog : Window
    {
        public PatchDownloadDialogViewModel? ViewModel => DataContext as PatchDownloadDialogViewModel;

        public PatchDownloadDialog()
        {
            InitializeComponent();
        }

        public PatchDownloadDialog(PatchManager manager)
            : this()
        {
            var viewModel = new PatchDownloadDialogViewModel(manager, AppServices.IsInitialized ? AppServices.Dispatcher : null);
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
            }
        }
    }
}
