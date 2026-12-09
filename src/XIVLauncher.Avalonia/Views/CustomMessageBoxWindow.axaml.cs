#nullable enable

using System;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Input;
using XIVLauncher.Services;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    public partial class CustomMessageBoxWindow : Window
    {
        private readonly CustomMessageBoxViewModel _viewModel;

        public CustomMessageBoxViewModel ViewModel => _viewModel;

        public CustomMessageBoxWindow()
            : this(new CustomMessageBoxViewModel())
        {
        }

        public CustomMessageBoxWindow(CustomMessageBoxViewModel viewModel)
        {
            _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));

            InitializeComponent();

            DataContext = _viewModel;
            _viewModel.RequestClose += OnViewModelRequestClose;
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);

            PlayIconSound(_viewModel.Icon);

            if (_viewModel.IsButton1Default && _viewModel.IsButton1Visible)
                Button1.Focus();
            else if (_viewModel.IsButton2Default && _viewModel.IsButton2Visible)
                Button2.Focus();
            else if (_viewModel.IsButton3Default && _viewModel.IsButton3Visible)
                Button3.Focus();
        }

        private void OnViewModelRequestClose(object? sender, EventArgs e)
        {
            Close(_viewModel.Result);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close(_viewModel.Result);
                e.Handled = true;
            }

            base.OnKeyDown(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            _viewModel.RequestClose -= OnViewModelRequestClose;
            _viewModel.Dispose();
            base.OnClosed(e);
        }

        private static void PlayIconSound(DialogIcon icon)
        {
            if (!OperatingSystem.IsWindows() || icon == DialogIcon.None)
                return;

            var soundType = icon switch
            {
                DialogIcon.Error => 0x00000010u,
                DialogIcon.Question => 0x00000020u,
                DialogIcon.Warning => 0x00000030u,
                DialogIcon.Information => 0x00000040u,
                _ => 0x00000000u,
            };

            _ = MessageBeep(soundType);
        }

        [DllImport("user32.dll")]
        private static extern bool MessageBeep(uint uType);
    }
}
