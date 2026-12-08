using System.ComponentModel;
using System.Windows;
using XIVLauncher.Common.Game.Patch;
using XIVLauncher.Services;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Windows
{
    /// <summary>
    /// Interaction logic for PatchDownloadDialog.xaml
    /// </summary>
    public partial class PatchDownloadDialog : Window
    {
        public PatchDownloadDialogViewModel ViewModel => DataContext as PatchDownloadDialogViewModel;

        public PatchDownloadDialog(PatchManager manager)
        {
            InitializeComponent();

            var viewModel = new PatchDownloadDialogViewModel(manager, AppServices.IsInitialized ? AppServices.Dispatcher : null);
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

        private void PatchDownloadDialog_OnClosing(object sender, CancelEventArgs e)
        {
            if (ViewModel != null && !ViewModel.CanClose)
                e.Cancel = true;
        }
    }
}
