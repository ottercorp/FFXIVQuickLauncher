#nullable enable

using System;
using Avalonia.Controls;
using Serilog;
using XIVLauncher.Services;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    public partial class SettingsControl : UserControl
    {
        public event EventHandler? SettingsDismissed;
        public event EventHandler? CloseMainWindowGracefully;

        private SettingsControlViewModel? ViewModel => DataContext as SettingsControlViewModel;

        public SettingsControl()
        {
            InitializeComponent();

            try
            {
                var viewModel = new SettingsControlViewModel();
                viewModel.SettingsDismissedRequested += OnSettingsDismissedRequested;
                viewModel.CloseMainWindowRequested += OnCloseMainWindowRequested;

                DataContext = viewModel;
                ReloadSettings();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Could not initialize SettingsControl");
                if (AppServices.IsInitialized)
                {
                    var result = AppServices.Dialog.Show(
                        "初始化设置失败，是否初始化默认设置并重新启动FFXIVLauncher？",
                        "XIVLauncherCN",
                        DialogButtons.YesNo,
                        DialogIcon.Error);
                    if (result == DialogResult.Yes)
                    {
                        App.ResetConfig();
                        Environment.Exit(0);
                    }
                }
            }
        }

        public void ReloadSettings()
        {
            ViewModel?.Load();
        }

        private void OnSettingsDismissedRequested(object? sender, EventArgs e)
        {
            SettingsDismissed?.Invoke(this, EventArgs.Empty);
        }

        private void OnCloseMainWindowRequested(object? sender, EventArgs e)
        {
            CloseMainWindowGracefully?.Invoke(this, EventArgs.Empty);
        }
    }
}
