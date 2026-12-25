#nullable enable

using System;
using Avalonia.Controls;
using Avalonia.Input;
using XIVLauncher.Avalonia.Services;
using XIVLauncher.Services;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views.Modern.Dialogs
{
    /// <summary>
    /// 现代模式专用更新日志弹窗。
    /// </summary>
    public partial class ModernChangelogWindow : Window
    {
        public ChangeLogWindowViewModel ViewModel { get; }

        public ModernChangelogWindow()
            : this(false)
        {
        }

        public ModernChangelogWindow(bool isUpdateNotice)
        {
            InitializeComponent();
            ModernWindowTheme.Apply(this);

            ViewModel = new ChangeLogWindowViewModel();
            ViewModel.IsUpdateNoticeVisible = isUpdateNotice;
            ViewModel.RequestClose += OnViewModelRequestClose;
            DataContext = ViewModel;
        }

        public void UpdateVersion(string version)
        {
            ViewModel.UpdateVersion(version);
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            AppServices.Platform.PlaySystemSound(DialogIcon.Information);
            ModernWindowTheme.PlayEntranceMotion(DialogCardRoot);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }

            base.OnKeyDown(e);
        }

        private void OnViewModelRequestClose(object? sender, EventArgs e)
        {
            Close();
        }

        protected override void OnClosed(EventArgs e)
        {
            ViewModel.RequestClose -= OnViewModelRequestClose;
            base.OnClosed(e);
        }
    }
}
