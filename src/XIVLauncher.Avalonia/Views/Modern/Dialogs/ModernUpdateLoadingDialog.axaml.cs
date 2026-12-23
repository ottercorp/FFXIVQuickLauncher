#nullable enable

using Avalonia.Controls;
using XIVLauncher.Avalonia.Services;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views.Modern.Dialogs
{
    /// <summary>
    /// 现代模式专用启动更新检查浮窗。
    /// </summary>
    public partial class ModernUpdateLoadingDialog : Window
    {
        public ModernUpdateLoadingDialog()
        {
            InitializeComponent();
            ModernWindowTheme.Apply(this);

            DataContext = new UpdateLoadingDialogViewModel();
        }
    }
}
