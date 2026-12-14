#nullable enable

using System;
using Avalonia.Controls;
using Avalonia.Threading;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    public partial class FirstTimeSetupWindow : Window
    {
        private readonly FirstTimeSetupViewModel _viewModel;

        public bool WasCompleted => _viewModel.WasCompleted;

        public FirstTimeSetupWindow()
        {
            InitializeComponent();

            _viewModel = new FirstTimeSetupViewModel();
            _viewModel.RequestClose += OnViewModelRequestClose;
            DataContext = _viewModel;
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);

            if (SetupCarousel.SelectedIndex != _viewModel.SelectedTabIndex)
            {
                SetupCarousel.SelectedIndex = _viewModel.SelectedTabIndex;
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (IsVisible)
                    _viewModel.Initialize();
            }, DispatcherPriority.Loaded);
        }

        private void OnViewModelRequestClose(object? sender, EventArgs e)
        {
            Close(_viewModel.WasCompleted);
        }

        protected override void OnClosed(EventArgs e)
        {
            _viewModel.RequestClose -= OnViewModelRequestClose;
            base.OnClosed(e);
        }
    }
}
