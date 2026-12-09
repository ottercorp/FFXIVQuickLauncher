#nullable enable

using Avalonia.Controls;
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
            _viewModel.RequestClose += (_, _) => Close();
            DataContext = _viewModel;

            Opened += (_, _) => _viewModel.Initialize();
        }
    }
}
