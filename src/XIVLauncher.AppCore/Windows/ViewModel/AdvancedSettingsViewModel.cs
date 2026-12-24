using System;
using CheapLoc;
using CommunityToolkit.Mvvm.Input;
using Serilog.Events;
using XIVLauncher.Common.Support;
using XIVLauncher.Settings;

namespace XIVLauncher.Windows.ViewModel;

public class AdvancedSettingsViewModel : ViewModelBase
{
    private readonly ILauncherSettingsV3 _settingsOverride;

    private bool _uniqueIdCacheEnabled;
    private bool _exitLauncherAfterGameExit = true;
    private bool _treatNonZeroExitCodeAsFailure;
    private bool _forceNorthAmerica;
    private int _channelIndex;
    private string _branchName = string.Empty;
    private bool _enableVerboseLog;
    private bool _wasCompleted;

    public event EventHandler RequestClose;

    public AdvancedSettingsViewModel(ILauncherSettingsV3 settings = null)
    {
        _settingsOverride = settings;

        AdvancedSettingsTitleLoc = Loc.Localize("AdvancedSettings", "XIVLauncher Advanced Settings");
        CloseLoc = Loc.Localize("OK", "OK");

        EnabledUidCacheLoc = Loc.Localize("EnabledUidCache", "Enable experimental UID cache (this will break on game updates!)");
        ResetUidCacheTipLoc = Loc.Localize("ResetUidCacheTip", "Hold control while starting the launcher to reset the UID cache");
        //EnableEncryptionLoc = Loc.Localize("EnableEncryption", "Enable encrypting arguments to the client");
        ExitLauncherAfterGameExitLoc = Loc.Localize("ExitLauncherAfterGameExitLoc", "Exit XIVLauncher after game exit");
        TreatNonZeroExitCodeAsFailureLoc = Loc.Localize("TreatNonZeroExitCodeAsFailureLoc", "Treat non-zero game exit code as failure");
        ForceNorthAmericaLoc = Loc.Localize("ForceNorthAmerica", "Always download North American news, headlines and banners");

        SaveCommand = new RelayCommand(Save, CanSave);
        CancelCommand = new RelayCommand(Cancel);
        ResetCacheCommand = new RelayCommand(ResetCache);

        Load();
    }

    private ILauncherSettingsV3 Settings => _settingsOverride ?? LauncherAppState.Settings;

    public IRelayCommand SaveCommand { get; }
    public IRelayCommand CancelCommand { get; }
    public IRelayCommand ResetCacheCommand { get; }

    public bool UniqueIdCacheEnabled
    {
        get => _uniqueIdCacheEnabled;
        set => SetProperty(ref _uniqueIdCacheEnabled, value);
    }

    public bool ExitLauncherAfterGameExit
    {
        get => _exitLauncherAfterGameExit;
        set => SetProperty(ref _exitLauncherAfterGameExit, value);
    }

    public bool TreatNonZeroExitCodeAsFailure
    {
        get => _treatNonZeroExitCodeAsFailure;
        set => SetProperty(ref _treatNonZeroExitCodeAsFailure, value);
    }

    public bool ForceNorthAmerica
    {
        get => _forceNorthAmerica;
        set => SetProperty(ref _forceNorthAmerica, value);
    }

    public string[] ChannelOptions { get; } = OperatingSystem.IsWindows()
        ? ["正式版", "测试版", "预览版", "其他分支"]
        : ["正式版", "测试版"];

    public int ChannelIndex
    {
        get => _channelIndex;
        set
        {
            if (SetProperty(ref _channelIndex, value))
            {
                OnPropertyChanged(nameof(IsCustomChannel));
                SaveCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool IsCustomChannel => ChannelIndex == 3;

    public string BranchName
    {
        get => _branchName;
        set
        {
            if (SetProperty(ref _branchName, value))
            {
                OnPropertyChanged(nameof(BranchHint));
                SaveCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string BranchHint => Updates.NormalizeChannel(BranchName) switch
    {
        "win" or "beta" or "win-preview" => "这是保留通道，请直接在更新通道中选择。",
        var name when !Updates.IsValidChannel(name) => "请输入分支名，仅支持英文字母、数字、点、下划线和短横线。",
        _ => "找不到该分支时，将临时检查正式版更新。",
    };

    private bool CanSave()
    {
        if (ChannelIndex < 0 || ChannelIndex >= ChannelOptions.Length)
            return false;
        if (!IsCustomChannel)
            return true;

        var channel = Updates.NormalizeChannel(BranchName);
        return channel is not ("win" or "beta" or "win-preview") && Updates.IsValidChannel(channel);
    }

    public bool EnableVerboseLog
    {
        get => _enableVerboseLog;
        set => SetProperty(ref _enableVerboseLog, value);
    }

    public bool WasCompleted
    {
        get => _wasCompleted;
        private set => SetProperty(ref _wasCompleted, value);
    }

    public void Load()
    {
        var settings = Settings;
        if (settings != null)
        {
            UniqueIdCacheEnabled = settings.UniqueIdCacheEnabled;
            ExitLauncherAfterGameExit = settings.ExitLauncherAfterGameExit ?? true;
            TreatNonZeroExitCodeAsFailure = settings.TreatNonZeroExitCodeAsFailure ?? false;
            ForceNorthAmerica = settings.ForceNorthAmerica ?? false;
            var channel = Updates.NormalizeChannel(settings.UpdateChannel);
            ChannelIndex = channel switch
            {
                "beta" => 1,
                "win-preview" when OperatingSystem.IsWindows() => 2,
                "win" => 0,
                _ => OperatingSystem.IsWindows() ? 3 : 0
            };
            BranchName = IsCustomChannel ? channel : string.Empty;
        }

        EnableVerboseLog = LogInit.LevelSwitch.MinimumLevel == LogEventLevel.Verbose;
    }

    public void Save()
    {
        var settings = Settings;
        if (settings != null)
        {
            if (!CanSave())
                return;

            var channel = ChannelIndex switch
            {
                0 => "win",
                1 => "beta",
                2 => "win-preview",
                _ => Updates.NormalizeChannel(BranchName)
            };

            settings.UniqueIdCacheEnabled = UniqueIdCacheEnabled;
            settings.ExitLauncherAfterGameExit = ExitLauncherAfterGameExit;
            settings.TreatNonZeroExitCodeAsFailure = TreatNonZeroExitCodeAsFailure;
            settings.ForceNorthAmerica = ForceNorthAmerica;
            settings.UpdateChannel = channel;
            settings.EnableBeta = channel == "beta";
            settings.EnableVerboseLog = EnableVerboseLog;
        }

        LogInit.LevelSwitch.MinimumLevel = EnableVerboseLog
            ? LogEventLevel.Verbose
            : LogInit.GetDefaultLevel();

        WasCompleted = true;
        RequestClose?.Invoke(this, EventArgs.Empty);
    }

    private void Cancel()
    {
        RequestClose?.Invoke(this, EventArgs.Empty);
    }

    private void ResetCache()
    {
        LauncherAppState.UniqueIdCache?.Reset();
    }

    public string AdvancedSettingsTitleLoc { get; private set; }
    public string CloseLoc { get; private set; }

    public string EnabledUidCacheLoc { get; private set; }
    public string ResetUidCacheTipLoc { get; private set; }

    //public string EnableEncryptionLoc { get; private set; }

    public string ExitLauncherAfterGameExitLoc { get; private set; }
    public string TreatNonZeroExitCodeAsFailureLoc { get; private set; }
    public string ForceNorthAmericaLoc { get; private set; }
}
