#nullable enable

using System;
using Avalonia.Controls;
using Avalonia.Threading;
using XIVLauncher.Common.PlatformAbstractions;
using XIVLauncher.Services;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    public partial class DalamudLoadingOverlayWindow : Window, IDalamudLoadingOverlay
    {
        private readonly DalamudLoadingOverlayViewModel _viewModel;
        private volatile bool _isClosed;

        public bool IsClosed => _isClosed;

        public DalamudLoadingOverlayWindow()
        {
            InitializeComponent();

            _viewModel = new DalamudLoadingOverlayViewModel();
            _viewModel.RequestShow += ViewModelOnRequestShow;
            _viewModel.RequestHide += ViewModelOnRequestHide;
            _viewModel.RequestClose += ViewModelOnRequestClose;
            DataContext = _viewModel;
        }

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

        private void ViewModelOnRequestShow(object? sender, EventArgs e)
        {
            PostToUiThread(Show);
        }

        private void ViewModelOnRequestHide(object? sender, EventArgs e)
        {
            PostToUiThread(Hide);
        }

        private void ViewModelOnRequestClose(object? sender, EventArgs e)
        {
            PostToUiThread(Close);
        }

        private void PostToUiThread(Action action)
        {
            if (_isClosed)
                return;

            void ExecuteIfOpen()
            {
                if (_isClosed)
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
            else if (Dispatcher.UIThread.CheckAccess())
            {
                ExecuteIfOpen();
            }
            else
            {
                Dispatcher.UIThread.Post(ExecuteIfOpen);
            }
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
    }
}
