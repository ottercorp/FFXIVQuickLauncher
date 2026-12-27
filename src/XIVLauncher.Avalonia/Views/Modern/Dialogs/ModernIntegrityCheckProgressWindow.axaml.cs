#nullable enable

using System;
using Avalonia.Controls;
using XIVLauncher.Avalonia.Services;
using XIVLauncher.Common.Game;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views.Modern.Dialogs
{
    /// <summary>
    /// 现代模式专用文件完整性校验进度浮窗。
    /// </summary>
    public partial class ModernIntegrityCheckProgressWindow : Window
    {
        private readonly IntegrityCheckProgressWindowViewModel _viewModel;

        public ModernIntegrityCheckProgressWindow()
        {
            InitializeComponent();
            ModernWindowTheme.Apply(this);

            _viewModel = new IntegrityCheckProgressWindowViewModel();
            DataContext = _viewModel;
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            ModernWindowTheme.PlayEntranceMotion(DialogCardRoot);
        }

        public void UpdateProgress(IntegrityCheck.IntegrityCheckProgress progress)
        {
            _viewModel.UpdateProgress(progress);
        }
    }
}
