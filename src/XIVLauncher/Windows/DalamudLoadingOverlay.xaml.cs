using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using XIVLauncher.Common.PlatformAbstractions;
using XIVLauncher.Services;
using XIVLauncher.Windows.ViewModel;
using XIVLauncher.Xaml;

namespace XIVLauncher.Windows
{
    /// <summary>
    /// Interaction logic for DalamudLoadingOverlay.xaml
    /// </summary>
    public partial class DalamudLoadingOverlay : Window, IDalamudLoadingOverlay
    {
        private readonly DalamudLoadingOverlayViewModel _viewModel;
        private volatile bool _isClosed;

        public DalamudLoadingOverlay()
        {
            InitializeComponent();

            _viewModel = new DalamudLoadingOverlayViewModel();
            _viewModel.RequestShow += ViewModelOnRequestShow;
            _viewModel.RequestHide += ViewModelOnRequestHide;
            _viewModel.RequestClose += ViewModelOnRequestClose;
            DataContext = _viewModel;

            var interop = new WindowInteropHelper(this);
            interop.EnsureHandle();
        }

        public bool IsClosed => _isClosed;

        public void SetStep(IDalamudLoadingOverlay.DalamudUpdateStep progress)
        {
            PostToUiThread(() => _viewModel.SetStep(progress));
        }

        public void SetVisible()
        {
            PostToUiThread(() => _viewModel.SetVisible());
        }

        public void SetInvisible()
        {
            PostToUiThread(() => _viewModel.SetInvisible());
        }

        public void ReportProgress(long? size, long downloaded, double? progress)
        {
            PostToUiThread(() => _viewModel.ReportProgress(size, downloaded, progress));
        }

        private void ViewModelOnRequestShow(object sender, EventArgs e)
        {
            PostToUiThread(Show);
        }

        private void ViewModelOnRequestHide(object sender, EventArgs e)
        {
            PostToUiThread(Hide);
        }

        private void ViewModelOnRequestClose(object sender, EventArgs e)
        {
            PostToUiThread(Close);
        }

        private void PostToUiThread(Action action)
        {
            if (_isClosed || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
                return;

            void ExecuteIfOpen()
            {
                if (_isClosed || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
                    return;

                action();
            }

            if (AppServices.IsInitialized)
            {
                if (AppServices.Dispatcher.CheckAccess())
                    ExecuteIfOpen();
                else
                    AppServices.Dispatcher.Post(ExecuteIfOpen);
            }
            else
            {
                if (Dispatcher.CheckAccess())
                    ExecuteIfOpen();
                else
                    Dispatcher.BeginInvoke((Action)ExecuteIfOpen);
            }
        }

        private void DalamudLoadingOverlay_OnLoaded(object sender, RoutedEventArgs e)
        {
            HideFromWindowSwitcher.Hide(this);
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            _isClosed = true;
            _viewModel.RequestShow -= ViewModelOnRequestShow;
            _viewModel.RequestHide -= ViewModelOnRequestHide;
            _viewModel.RequestClose -= ViewModelOnRequestClose;
            _viewModel.Dispose();
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            DragMove();
        }
    }
}
