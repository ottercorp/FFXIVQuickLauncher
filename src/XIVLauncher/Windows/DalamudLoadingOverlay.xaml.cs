using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using XIVLauncher.Common.PlatformAbstractions;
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

        public bool IsClosed { get; private set; }

        public void SetStep(IDalamudLoadingOverlay.DalamudUpdateStep progress)
        {
            InvokeOnOverlayDispatcher(() => _viewModel.SetStep(progress));
        }

        public void SetVisible()
        {
            InvokeOnOverlayDispatcher(() => _viewModel.SetVisible());
        }

        public void SetInvisible()
        {
            InvokeOnOverlayDispatcher(() => _viewModel.SetInvisible());
        }

        public void ReportProgress(long? size, long downloaded, double? progress)
        {
            InvokeOnOverlayDispatcher(() => _viewModel.ReportProgress(size, downloaded, progress));
        }

        private void ViewModelOnRequestShow(object sender, EventArgs e)
        {
            BeginInvokeOnOverlayDispatcher(Show);
        }

        private void ViewModelOnRequestHide(object sender, EventArgs e)
        {
            BeginInvokeOnOverlayDispatcher(Hide);
        }

        private void ViewModelOnRequestClose(object sender, EventArgs e)
        {
            BeginInvokeOnOverlayDispatcher(Close);
        }

        private void InvokeOnOverlayDispatcher(Action action)
        {
            if (IsClosed || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
                return;

            if (Dispatcher.CheckAccess())
                action();
            else
                Dispatcher.Invoke(action);
        }

        private void BeginInvokeOnOverlayDispatcher(Action action)
        {
            if (IsClosed || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
                return;

            if (Dispatcher.CheckAccess())
                action();
            else
                Dispatcher.BeginInvoke(action);
        }

        private void DalamudLoadingOverlay_OnLoaded(object sender, RoutedEventArgs e)
        {
            HideFromWindowSwitcher.Hide(this);
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            IsClosed = true;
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
