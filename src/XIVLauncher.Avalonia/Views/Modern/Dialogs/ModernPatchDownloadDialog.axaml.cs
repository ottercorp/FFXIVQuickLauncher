#nullable enable

using System;
using Avalonia;
using Avalonia.Controls;
using XIVLauncher.Avalonia.Services;
using XIVLauncher.Common.Game.Patch;
using XIVLauncher.Services;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views.Modern.Dialogs
{
    /// <summary>
    /// 现代模式专用补丁下载与安装进度浮窗。
    /// </summary>
    public partial class ModernPatchDownloadDialog : Window
    {
        public PatchDownloadDialogViewModel? ViewModel => DataContext as PatchDownloadDialogViewModel;

        public ModernPatchDownloadDialog()
        {
            InitializeComponent();
            ModernWindowTheme.Apply(this);
        }

        public ModernPatchDownloadDialog(PatchManager manager)
            : this()
        {
            var viewModel = new PatchDownloadDialogViewModel(manager, AppServices.IsInitialized ? AppServices.Dispatcher : null);
            DataContext = viewModel;

            PropertyChanged += (_, args) =>
            {
                if (args.Property == IsVisibleProperty)
                {
                    if (IsVisible)
                        viewModel.StartMonitoring();
                    else
                        viewModel.StopMonitoring();
                }
            };

            Closing += OnWindowClosing;
            Closed += (_, _) => viewModel.Dispose();
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            ModernWindowTheme.PlayEntranceMotion(DialogCardRoot);
        }

        private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
        {
            if (ViewModel != null && !ViewModel.CanClose)
            {
                e.Cancel = true;
            }
        }
    }
}
