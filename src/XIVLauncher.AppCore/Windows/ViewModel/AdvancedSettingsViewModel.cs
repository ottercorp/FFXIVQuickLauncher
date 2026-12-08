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
    private bool _enableBeta;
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

        SaveCommand = new RelayCommand(Save);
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

    public bool EnableBeta
    {
        get => _enableBeta;
        set => SetProperty(ref _enableBeta, value);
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
            EnableBeta = settings.EnableBeta ?? false;
        }

        EnableVerboseLog = LogInit.LevelSwitch.MinimumLevel == LogEventLevel.Verbose;
    }

    public void Save()
    {
        var settings = Settings;
        if (settings != null)
        {
            settings.UniqueIdCacheEnabled = UniqueIdCacheEnabled;
            settings.ExitLauncherAfterGameExit = ExitLauncherAfterGameExit;
            settings.TreatNonZeroExitCodeAsFailure = TreatNonZeroExitCodeAsFailure;
            settings.ForceNorthAmerica = ForceNorthAmerica;
            settings.EnableBeta = EnableBeta;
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
