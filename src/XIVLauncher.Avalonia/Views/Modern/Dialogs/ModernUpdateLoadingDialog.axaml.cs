#nullable enable

using System;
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

            // 仅在本次启动确实会触发现代模式自动登录时提示按住 Shift 跳过
            AutoLoginDisclaimer.IsVisible = !App.InjectMode
                && MainWindowViewModel.ShouldModernAutoSignIn(App.Settings, App.AccountManager?.CurrentAccount);

            DataContext = new UpdateLoadingDialogViewModel();
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            ModernWindowTheme.PlayEntranceMotion(DialogCardRoot);
        }
    }
}
