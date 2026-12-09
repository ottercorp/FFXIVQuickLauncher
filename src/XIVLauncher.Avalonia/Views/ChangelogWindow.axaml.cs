#nullable enable

using System;
using System.Runtime.InteropServices;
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

            if (OperatingSystem.IsWindows())
            {
                _ = MessageBeep(0x00000040u);
            }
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

        [DllImport("user32.dll")]
        private static extern bool MessageBeep(uint uType);
    }
}
