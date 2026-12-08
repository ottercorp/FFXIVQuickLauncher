using System.Media;
using System.Windows;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Windows
{
    /// <summary>
    /// Interaction logic for ChangelogWindow.xaml
    /// </summary>
    public partial class ChangelogWindow : Window
    {
        public ChangeLogWindowViewModel ViewModel { get; }

        public ChangelogWindow(bool isUpdateNotice)
        {
            InitializeComponent();

            ViewModel = new ChangeLogWindowViewModel();
            ViewModel.RequestClose += (_, _) => Close();
            DataContext = ViewModel;

            Activate();
            Topmost = true;
            Topmost = false;
            Focus();
        }

        public void UpdateVersion(string version)
        {
            ViewModel.UpdateVersion(version);
        }

        public new void Show()
        {
            SystemSounds.Asterisk.Play();
            base.Show();
        }

        public new bool? ShowDialog()
        {
            SystemSounds.Asterisk.Play();
            return base.ShowDialog();
        }
    }
}
