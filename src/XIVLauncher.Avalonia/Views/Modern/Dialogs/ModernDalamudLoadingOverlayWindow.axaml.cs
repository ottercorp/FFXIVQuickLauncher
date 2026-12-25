#nullable enable

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using XIVLauncher.Avalonia.Services;
using XIVLauncher.Common.PlatformAbstractions;
using XIVLauncher.Services;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views.Modern.Dialogs
{
    /// <summary>
    /// 现代模式专用 Dalamud 后台更新悬浮进度卡。
    /// </summary>
    public partial class ModernDalamudLoadingOverlayWindow : Window, IDalamudLoadingOverlay
    {
        private readonly DalamudLoadingOverlayViewModel _viewModel;
        private volatile bool _isClosed;

        public bool IsClosed => _isClosed;

        public ModernDalamudLoadingOverlayWindow()
        {
            InitializeComponent();
            ModernWindowTheme.Apply(this);

            Position = new PixelPoint(0, 0);

            _viewModel = new DalamudLoadingOverlayViewModel();
            _viewModel.RequestShow += ViewModelOnRequestShow;
            _viewModel.RequestHide += ViewModelOnRequestHide;
            _viewModel.RequestClose += ViewModelOnRequestClose;
            DataContext = _viewModel;
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);

            Position = new PixelPoint(0, 0);
            ModernWindowTheme.PlayEntranceMotion(DialogCardRoot);

            var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle != IntPtr.Zero)
            {
                AppServices.Platform.HideWindowFromTaskSwitcher(handle);
            }
        }

        public void SetStep(IDalamudLoadingOverlay.DalamudUpdateStep progress) =>
            PostToUiThread(() => _viewModel.SetStep(progress));

        public void SetVisible() =>
            PostToUiThread(() => _viewModel.SetVisible());

        public void SetInvisible() =>
            PostToUiThread(() => _viewModel.SetInvisible());

        public void ReportProgress(long? size, long downloaded, double? progress) =>
            PostToUiThread(() => _viewModel.ReportProgress(size, downloaded, progress));

        private void ViewModelOnRequestShow(object? sender, EventArgs e) => PostToUiThread(Show);
        private void ViewModelOnRequestHide(object? sender, EventArgs e) => PostToUiThread(Hide);
        private void ViewModelOnRequestClose(object? sender, EventArgs e) => PostToUiThread(Close);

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
