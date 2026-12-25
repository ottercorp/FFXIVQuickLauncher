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
    /// 现代模式专用游戏文件修复进度浮窗。
    /// </summary>
    public partial class ModernGameRepairProgressWindow : Window
    {
        private GameRepairProgressWindowViewModel? ViewModel => DataContext as GameRepairProgressWindowViewModel;

        public ModernGameRepairProgressWindow()
        {
            InitializeComponent();
            ModernWindowTheme.Apply(this);
        }

        public ModernGameRepairProgressWindow(PatchVerifier verify)
            : this()
        {
            var viewModel = new GameRepairProgressWindowViewModel(verify, AppServices.IsInitialized ? AppServices.Dispatcher : null);
            DataContext = viewModel;
            CancelButton.Content = ModernWindowTheme.CleanButtonLabel(viewModel.CancelWithShortcutLoc);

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
                ViewModel.TryCancel();
            }
        }
    }
}
