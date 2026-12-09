#nullable enable

using Avalonia.Controls;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    public partial class ChangelogWindow : Window
    {
        public ChangeLogWindowViewModel ViewModel { get; }

        public ChangelogWindow()
            : this(false)
        {
        }

        public ChangelogWindow(bool isUpdateNotice)
        {
            InitializeComponent();

            ViewModel = new ChangeLogWindowViewModel();
            ViewModel.IsUpdateNoticeVisible = isUpdateNotice;
            ViewModel.RequestClose += (_, _) => Close();
            DataContext = ViewModel;
        }

        public void UpdateVersion(string version)
        {
            ViewModel.UpdateVersion(version);
        }
    }
}
