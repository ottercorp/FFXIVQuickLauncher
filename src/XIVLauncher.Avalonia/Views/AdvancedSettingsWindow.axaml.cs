#nullable enable

using System;
using Avalonia.Controls;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    public partial class AdvancedSettingsWindow : Window
    {
        private readonly AdvancedSettingsViewModel _viewModel;

        public bool WasCompleted => _viewModel.WasCompleted;

        public AdvancedSettingsWindow()
        {
            InitializeComponent();

            _viewModel = new AdvancedSettingsViewModel();
            _viewModel.RequestClose += OnViewModelRequestClose;
            DataContext = _viewModel;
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
