#nullable enable

using Avalonia.Controls;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    public partial class UpdateLoadingDialog : Window
    {
        public UpdateLoadingDialog()
        {
            InitializeComponent();
            DataContext = new UpdateLoadingDialogViewModel();
        }
    }
}
