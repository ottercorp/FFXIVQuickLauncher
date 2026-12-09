#nullable enable

using System;
using Avalonia.Controls;
using Avalonia.Input;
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
    }
}
