using System.Windows;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Windows
{
    /// <summary>
    ///     Interaction logic for FirstTimeSetup.xaml
    /// </summary>
    public partial class FirstTimeSetup : Window
    {
        private readonly FirstTimeSetupViewModel _viewModel;

        public bool WasCompleted => _viewModel.WasCompleted;

        public FirstTimeSetup()
        {
            InitializeComponent();

            _viewModel = new FirstTimeSetupViewModel();
            _viewModel.RequestClose += (_, _) => Close();
            DataContext = _viewModel;

            Loaded += (_, _) => _viewModel.Initialize();
        }
    }
}
