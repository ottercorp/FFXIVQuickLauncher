using Serilog;
using Serilog.Core;
using Serilog.Events;
using System.Windows;
using XIVLauncher.Common.Support;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Windows
{
    /// <summary>
    ///     Interaction logic for FirstTimeSetup.xaml
    /// </summary>
    public partial class AdvancedSettingsWindow : Window
    {
        public bool WasCompleted { get; private set; } = false;

        public AdvancedSettingsWindow()
        {
            InitializeComponent();

            this.DataContext = new AdvancedSettingsViewModel();
            Load();
        }

        private void Load()
        {
            UidCacheCheckBox.IsChecked = App.Settings.UniqueIdCacheEnabled;
            ExitLauncherAfterGameExitCheckbox.IsChecked = App.Settings.ExitLauncherAfterGameExit ?? true;
            TreatNonZeroExitCodeAsFailureCheckbox.IsChecked = App.Settings.TreatNonZeroExitCodeAsFailure ?? false;
            ForceNorthAmericaCheckbox.IsChecked = App.Settings.ForceNorthAmerica ?? false;
            var channel = Updates.NormalizeChannel(App.Settings.UpdateChannel);
            StableChannel.IsChecked = channel == "win";
            BetaChannel.IsChecked = channel == "beta";
            CustomChannel.IsChecked = channel != "win" && channel != "beta";
            if (CustomChannel.IsChecked == true)
                BranchName.Text = channel;
            EnableVerboseLog.IsChecked = LogInit.LevelSwitch.MinimumLevel == LogEventLevel.Verbose;
        }

        private void Save(string channel)
        {
            App.Settings.UniqueIdCacheEnabled = UidCacheCheckBox.IsChecked == true;
            App.Settings.ExitLauncherAfterGameExit = ExitLauncherAfterGameExitCheckbox.IsChecked == true;
            App.Settings.TreatNonZeroExitCodeAsFailure = TreatNonZeroExitCodeAsFailureCheckbox.IsChecked == true;
            App.Settings.ForceNorthAmerica = ForceNorthAmericaCheckbox.IsChecked == true;
            App.Settings.UpdateChannel = channel;
            App.Settings.EnableBeta = channel == "beta";
            App.Settings.EnableVerboseLog = EnableVerboseLog.IsChecked == true;
            if (EnableVerboseLog.IsChecked == true)
            {
                LogInit.LevelSwitch.MinimumLevel = LogEventLevel.Verbose;
            }
            else
            {
                LogInit.LevelSwitch.MinimumLevel = LogInit.GetDefaultLevel();
            }
        }

        private void CloseButton_OnClick(object sender, RoutedEventArgs e)
        {
            var channel = CustomChannel.IsChecked == true ? Updates.NormalizeChannel(BranchName.Text)
                : BetaChannel.IsChecked == true ? "beta" : "win";
            if (CustomChannel.IsChecked == true && (channel is "win" or "beta" || !Updates.IsValidChannel(channel)))
            {
                var message = channel is "win" or "beta"
                    ? "win 和 beta 是保留通道，请直接选择正式版或测试版。"
                    : "请输入分支名，仅支持英文字母、数字、点、下划线和短横线。";
                CustomMessageBox.Show(message, "更新通道", MessageBoxButton.OK, MessageBoxImage.Warning, parentWindow: this);
                BranchName.Focus();
                return;
            }

            Save(channel);
            Close();
        }

        private void ResetCacheButton_OnClick(object sender, RoutedEventArgs e)
        {
            App.UniqueIdCache.Reset();
        }
    }
}
