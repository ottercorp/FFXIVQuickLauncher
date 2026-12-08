using System.Windows;
using System.Windows.Input;
using XIVLauncher.Common.Game;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Windows
{
    /// <summary>
    ///     Interaction logic for IntegrityCheckProgressWindow.xaml
    /// </summary>
    public partial class IntegrityCheckProgressWindow : Window
    {
        private readonly IntegrityCheckProgressWindowViewModel _viewModel;

        public IntegrityCheckProgressWindow()
        {
            InitializeComponent();

            _viewModel = new IntegrityCheckProgressWindowViewModel();
            DataContext = _viewModel;

            MouseMove += IntegrityCheckProgressWindow_OnMouseMove;
        }

        private void IntegrityCheckProgressWindow_OnMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
                DragMove();
        }

        public void UpdateProgress(IntegrityCheck.IntegrityCheckProgress progress)
        {
            _viewModel.UpdateProgress(progress);
        }
    }
}