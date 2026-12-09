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

            AutoLoginDisclaimer.IsVisible = App.Settings?.AutologinEnabled ?? false;
            ResetUidCacheDisclaimer.IsVisible = App.Settings?.UniqueIdCacheEnabled ?? false;

            DataContext = new UpdateLoadingDialogViewModel();
        }
    }
}
