using System.Windows;
using XIVLauncher.Common.Addon.Implementations;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Windows
{
    /// <summary>
    ///     Interaction logic for GenericAddonSetupWindow.xaml
    /// </summary>
    public partial class GenericAddonSetupWindow : Window
    {
        private readonly GenericAddonSetupWindowViewModel _viewModel;

        public GenericAddon Result => _viewModel.Result;

        public GenericAddonSetupWindow(GenericAddon addon = null)
        {
            InitializeComponent();

            _viewModel = new GenericAddonSetupWindowViewModel(addon);
            _viewModel.RequestClose += (_, _) => Close();
            DataContext = _viewModel;
        }
    }
}