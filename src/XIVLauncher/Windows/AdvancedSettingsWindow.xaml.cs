using System.Windows;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Windows
{
    /// <summary>
    ///     Interaction logic for FirstTimeSetup.xaml
    /// </summary>
    public partial class AdvancedSettingsWindow : Window
    {
        private readonly AdvancedSettingsViewModel _viewModel;

        public bool WasCompleted => _viewModel.WasCompleted;

        public AdvancedSettingsWindow()
        {
            InitializeComponent();

            _viewModel = new AdvancedSettingsViewModel();
            _viewModel.RequestClose += (_, _) => Close();
            DataContext = _viewModel;
        }
    }
}
