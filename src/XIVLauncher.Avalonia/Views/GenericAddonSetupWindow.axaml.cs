#nullable enable

using System;
using Avalonia.Controls;
using XIVLauncher.Common.Addon.Implementations;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    public partial class GenericAddonSetupWindow : Window
    {
        private readonly GenericAddonSetupWindowViewModel _viewModel;

        public GenericAddon? Result => _viewModel.Result;

        public GenericAddonSetupWindow()
            : this(null)
        {
        }

        public GenericAddonSetupWindow(GenericAddon? addon)
        {
            InitializeComponent();

            _viewModel = new GenericAddonSetupWindowViewModel(addon);
            _viewModel.RequestClose += OnViewModelRequestClose;
            DataContext = _viewModel;
        }

        private void OnViewModelRequestClose(object? sender, EventArgs e)
        {
            Close(_viewModel.Result);
        }

        protected override void OnClosed(EventArgs e)
        {
            _viewModel.RequestClose -= OnViewModelRequestClose;
            base.OnClosed(e);
        }
    }
}
