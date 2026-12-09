#nullable enable

using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using XIVLauncher.Common.PlatformAbstractions;
using XIVLauncher.Services;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    public partial class DalamudLoadingOverlayWindow : Window, IDalamudLoadingOverlay
    {
        private const int GwlExStyle = -20;
        private const long WsExToolWindow = 0x00000080L;

        private readonly DalamudLoadingOverlayViewModel _viewModel;
        private volatile bool _isClosed;

        public bool IsClosed => _isClosed;

        public DalamudLoadingOverlayWindow()
        {
            InitializeComponent();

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

            if (OperatingSystem.IsWindows())
            {
                var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
                if (handle != IntPtr.Zero)
                {
                    ApplyToolWindowStyle(handle);
                }
            }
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

        private static void ApplyToolWindowStyle(IntPtr hwnd)
        {
            var exStyle = GetWindowLongAuto(hwnd, GwlExStyle).ToInt64();
            exStyle |= WsExToolWindow;
            _ = SetWindowLongAuto(hwnd, GwlExStyle, new IntPtr(exStyle));
        }

        private static IntPtr GetWindowLongAuto(IntPtr hwnd, int index)
            => IntPtr.Size == 4 ? new IntPtr(GetWindowLong32(hwnd, index)) : GetWindowLongPtr64(hwnd, index);

        private static IntPtr SetWindowLongAuto(IntPtr hwnd, int index, IntPtr value)
            => IntPtr.Size == 4 ? new IntPtr(SetWindowLong32(hwnd, index, value.ToInt32())) : SetWindowLongPtr64(hwnd, index, value);

        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
    }
}
