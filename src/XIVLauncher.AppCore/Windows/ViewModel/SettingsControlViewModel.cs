using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CheapLoc;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using XIVLauncher.Accounts;
using XIVLauncher.Accounts.Cred;
using XIVLauncher.Common;
using XIVLauncher.Common.Addon;
using XIVLauncher.Common.Addon.Implementations;
using XIVLauncher.Common.Dalamud;
using XIVLauncher.Common.Game;
using XIVLauncher.Common.Game.Patch.Acquisition;
using XIVLauncher.Common.Game.Patch.Acquisition.Aria;
using XIVLauncher.Common.Util;
using XIVLauncher.Services;
using XIVLauncher.Settings;
using XIVLauncher.Support;

namespace XIVLauncher.Windows.ViewModel
{
    public class SettingsControlViewModel : ViewModelBase
    {
        private const int BytesToMb = 1048576;

        private readonly ILauncherSettingsV3 _settingsOverride;
        private readonly AccountManager _accountManagerOverride;
        private readonly IDialogService _dialogServiceOverride;
        private readonly IWindowService _windowServiceOverride;
        private readonly IShellService _shellServiceOverride;
        private readonly IUiDispatcher _uiDispatcherOverride;

        private bool _isLoading;
        private bool _hasTriggeredLogo;

        private string _gamePath;
        private string _compatibilityToolPath;
        public bool IsWindows => OperatingSystem.IsWindows();
        public bool HasGameRuntime => AppServices.Platform.GameRuntime != null;
        public string RuntimePathHint => AppServices.Platform.GameRuntime?.PathHint;
        public string CompatibilityToolPath
        {
            get => _compatibilityToolPath;
            set => SetProperty(ref _compatibilityToolPath, value);
        }

        private string _patchPath;
        private string _additionalLaunchArgs;
        private int _selectedDpiAwarenessIndex = (int)DpiAwareness.Unaware;
        private int _selectedClientLanguageIndex = (int)ClientLanguage.English;
        private int _selectedLauncherLanguageIndex = (int)LauncherLanguage.English;
        private int _selectedCredTypeIndex = (int)CredType.WindowsCredManager;
        private int _selectedPatchAcquisitionMethodIndex = (int)AcquisitionMethod.Aria;
        private int _selectedUiStyleIndex = (int)LauncherUiStyle.Classic;
        private int _selectedModernThemeModeIndex = (int)ModernThemeMode.Dark;
        private string _selectedModernAccentColor = ModernAccentColors.Default;
        private int _selectedModernWallpaperIndex = 11;
        private string _modernCustomWallpaperPath;
        private bool _isModernNoticeListExpanded;
        private int _selectedModernNoticePositionIndex = (int)ModernNoticePosition.TopLeft;

        private bool _otpServerEnabled;
        private bool _autoStartSteam;
        private bool _isFreeTrial;
        private bool _askBeforePatching;
        private bool _keepPatches;
        private bool _enableDalamud;

        private bool _isDalamudChannelRelease = true;
        private bool _isDalamudChannelBeta;
        private bool _isDalamudChannelStaging;
        private string _dalamudBetaKey = string.Empty;
        private decimal? _dalamudInjectionDelay = 0m;
        private bool _isDalamudLoadMethodEntryPoint = true;
        private bool _isDalamudLoadMethodDllInject;

        private decimal? _speedLimit = 0m;

        private AddonEntry _selectedAddon;

        private bool _isLanguageNoticeVisible;
        private string _gamePathSafeguardText;
        private bool _isGamePathSafeguardVisible;
        private string _versionText;
        private bool _hasUnsavedChanges;
        private SettingsSnapshot _savedSettingsSnapshot;

        /// <summary>
        /// 标记最近一次保存是否更改了影响新闻/公告拉取的语言配置，便于宿主按需决定是否重新拉取网络头条。
        /// </summary>
        public bool LastSaveChangedHeadlinesSource { get; private set; }

        public event EventHandler SettingsDismissedRequested;
        public event EventHandler CloseMainWindowRequested;

        public SettingsControlViewModel(
            ILauncherSettingsV3 settings = null,
            AccountManager accountManager = null,
            IDialogService dialogService = null,
            IWindowService windowService = null,
            IShellService shellService = null,
            IUiDispatcher uiDispatcher = null)
        {
            _settingsOverride = settings;
            _accountManagerOverride = accountManager;
            _dialogServiceOverride = dialogService;
            _windowServiceOverride = windowService;
            _shellServiceOverride = shellService;
            _uiDispatcherOverride = uiDispatcher;

            SetupLoc();

            AcceptCommand = new AsyncRelayCommand(SaveAsync);
            AddAddonCommand = new AsyncRelayCommand(AddAddonAsync);
            EditAddonCommand = new AsyncRelayCommand<AddonEntry>(EditAddonAsync);
            RemoveAddonCommand = new RelayCommand(RemoveAddon, () => SelectedAddon != null);
            SaveAddonListCommand = new RelayCommand(PersistAddonList);
            RunIntegrityCheckCommand = new AsyncRelayCommand(RunIntegrityCheckAsync, () => IsRunIntegrityCheckPossible);

            OpenPluginsFolderCommand = new RelayCommand(OpenPluginsFolder);
            OpenGitHubCommand = new RelayCommand(OpenGitHub);
            OpenFaqCommand = new RelayCommand(OpenFaq);
            OpenQQChannelCommand = new RelayCommand(OpenQQChannel);
            OpenBackupToolCommand = new RelayCommand(OpenBackupTool);
            StartOriginalLauncherCommand = new RelayCommand(StartOriginalLauncher);
            OpenLicenseCommand = new RelayCommand(OpenLicense);
            OpenI18nCommand = new RelayCommand(OpenI18n);
            OpenOtpLearnMoreCommand = new RelayCommand(OpenOtpLearnMore);

            OpenFirstTimeSetupCommand = new AsyncRelayCommand(OpenFirstTimeSetupAsync);
            OpenAdvancedSettingsCommand = new AsyncRelayCommand(OpenAdvancedSettingsAsync);
            ShowChangelogCommand = new AsyncRelayCommand(ShowChangelogAsync);
            LogoClickCommand = new AsyncRelayCommand(HandleLogoClickAsync);
        }

        private ILauncherSettingsV3 Settings => _settingsOverride ?? LauncherAppState.Settings;
        private AccountManager AccountManager => _accountManagerOverride ?? LauncherAppState.AccountManager;
        private IDialogService DialogService => _dialogServiceOverride ?? AppServices.Dialog;
        private IWindowService WindowService => _windowServiceOverride ?? AppServices.Windows;
        private IShellService ShellService => _shellServiceOverride ?? AppServices.Shell;
        private IUiDispatcher UiDispatcher => _uiDispatcherOverride ?? AppServices.Dispatcher;

        public IAsyncRelayCommand AcceptCommand { get; }
        public IAsyncRelayCommand AddAddonCommand { get; }
        public IAsyncRelayCommand<AddonEntry> EditAddonCommand { get; }
        public IRelayCommand RemoveAddonCommand { get; }
        public IRelayCommand SaveAddonListCommand { get; }
        public IAsyncRelayCommand RunIntegrityCheckCommand { get; }

        public IRelayCommand OpenPluginsFolderCommand { get; }
        public IRelayCommand OpenGitHubCommand { get; }
        public IRelayCommand OpenFaqCommand { get; }
        public IRelayCommand OpenQQChannelCommand { get; }
        public IRelayCommand OpenBackupToolCommand { get; }
        public IRelayCommand StartOriginalLauncherCommand { get; }
        public IRelayCommand OpenLicenseCommand { get; }
        public IRelayCommand OpenI18nCommand { get; }
        public IRelayCommand OpenOtpLearnMoreCommand { get; }

        public IAsyncRelayCommand OpenFirstTimeSetupCommand { get; }
        public IAsyncRelayCommand OpenAdvancedSettingsCommand { get; }
        public IAsyncRelayCommand ShowChangelogCommand { get; }
        public IAsyncRelayCommand LogoClickCommand { get; }

        public ObservableCollection<AddonEntry> AddonList { get; } = new();

        public AddonEntry SelectedAddon
        {
            get => _selectedAddon;
            set
            {
                if (SetProperty(ref _selectedAddon, value))
                    RemoveAddonCommand.NotifyCanExecuteChanged();
            }
        }

        /// <summary>
        /// Gets a value indicating whether the "Run Integrity Checks" button is enabled.
        /// </summary>
        public bool IsRunIntegrityCheckPossible =>
            !string.IsNullOrEmpty(GamePath) && Directory.Exists(GamePath);

        /// <summary>
        /// Gets or sets the path to the game folder.
        /// </summary>
        public string GamePath
        {
            get => _gamePath;
            set
            {
                if (SetProperty(ref _gamePath, value))
                {
                    OnPropertyChanged(nameof(IsRunIntegrityCheckPossible));
                    RunIntegrityCheckCommand.NotifyCanExecuteChanged();
                    UpdateGamePathSafeguard();
                }
            }
        }

        /// <summary>
        /// Gets or sets the path to the patch download folder.
        /// </summary>
        public string PatchPath
        {
            get => _patchPath;
            set => SetProperty(ref _patchPath, value);
        }

        public string AdditionalLaunchArgs
        {
            get => _additionalLaunchArgs;
            set => SetProperty(ref _additionalLaunchArgs, value);
        }

        public int SelectedDpiAwarenessIndex
        {
            get => _selectedDpiAwarenessIndex;
            set => SetProperty(ref _selectedDpiAwarenessIndex, value);
        }

        public int SelectedClientLanguageIndex
        {
            get => _selectedClientLanguageIndex;
            set => SetProperty(ref _selectedClientLanguageIndex, value);
        }

        public int SelectedLauncherLanguageIndex
        {
            get => _selectedLauncherLanguageIndex;
            set
            {
                if (SetProperty(ref _selectedLauncherLanguageIndex, value) && !_isLoading)
                    IsLanguageNoticeVisible = true;
            }
        }

        public int SelectedCredTypeIndex
        {
            get => _selectedCredTypeIndex;
            set => SetProperty(ref _selectedCredTypeIndex, value);
        }

        public int SelectedUiStyleIndex
        {
            get => _selectedUiStyleIndex;
            set
            {
                if (SetProperty(ref _selectedUiStyleIndex, value))
                    OnPropertyChanged(nameof(IsModernUiSelected));
            }
        }

        public bool IsModernUiSelected => SelectedUiStyleIndex == (int)LauncherUiStyle.Modern;

        public int SelectedModernThemeModeIndex
        {
            get => _selectedModernThemeModeIndex;
            set => SetProperty(ref _selectedModernThemeModeIndex, value);
        }

        public string SelectedModernAccentColor
        {
            get => _selectedModernAccentColor;
            set => SetProperty(ref _selectedModernAccentColor, NormalizeModernAccentColor(value));
        }

        public int SelectedModernWallpaperIndex
        {
            get => _selectedModernWallpaperIndex;
            set => SetProperty(ref _selectedModernWallpaperIndex, NormalizeWallpaperIndex(value));
        }

        public string ModernCustomWallpaperPath
        {
            get => _modernCustomWallpaperPath;
            set
            {
                var normalized = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
                if (SetProperty(ref _modernCustomWallpaperPath, normalized))
                    OnPropertyChanged(nameof(IsCustomWallpaperSelected));
            }
        }

        public bool IsCustomWallpaperSelected => !string.IsNullOrEmpty(ModernCustomWallpaperPath);

        public bool IsModernNoticeListExpanded
        {
            get => _isModernNoticeListExpanded;
            set => SetProperty(ref _isModernNoticeListExpanded, value);
        }

        public int SelectedModernNoticePositionIndex
        {
            get => _selectedModernNoticePositionIndex;
            set => SetProperty(ref _selectedModernNoticePositionIndex, (int)NormalizeModernNoticePosition((ModernNoticePosition)value));
        }

        public bool IsAriaAvailable => AriaHttpPatchAcquisition.IsAvailable();

        public int SelectedPatchAcquisitionMethodIndex
        {
            get => _selectedPatchAcquisitionMethodIndex;
            set => SetProperty(ref _selectedPatchAcquisitionMethodIndex, value);
        }

        public bool OtpServerEnabled
        {
            get => _otpServerEnabled;
            set => SetProperty(ref _otpServerEnabled, value);
        }

        public bool AutoStartSteam
        {
            get => _autoStartSteam;
            set => SetProperty(ref _autoStartSteam, value);
        }

        public bool IsFreeTrial
        {
            get => _isFreeTrial;
            set
            {
                if (SetProperty(ref _isFreeTrial, value) && !_isLoading && LauncherAppState.Steam?.AsyncStartTask != null)
                {
                    DialogService.Show(
                        Loc.Localize("SteamFtToggleAutoStartWarning", "To apply this setting, XIVLauncher needs to restart.\nPlease reopen XIVLauncher."),
                        "XIVLauncherCN",
                        DialogButtons.OK,
                        DialogIcon.Information,
                        showHelpLinks: false,
                        showDiscordLink: false);

                    if (Settings != null)
                        Settings.IsFt = value;

                    CloseMainWindowRequested?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        public bool AskBeforePatching
        {
            get => _askBeforePatching;
            set => SetProperty(ref _askBeforePatching, value);
        }

        public bool KeepPatches
        {
            get => _keepPatches;
            set => SetProperty(ref _keepPatches, value);
        }

        public bool EnableDalamud
        {
            get => _enableDalamud;
            set
            {
                if (SetProperty(ref _enableDalamud, value) && value && !_isLoading)
                    CheckDalamudCompatibility();
            }
        }

        public bool IsDalamudChannelRelease
        {
            get => _isDalamudChannelRelease;
            set => SetProperty(ref _isDalamudChannelRelease, value);
        }

        public bool IsDalamudChannelBeta
        {
            get => _isDalamudChannelBeta;
            set => SetProperty(ref _isDalamudChannelBeta, value);
        }

        public bool IsDalamudChannelStaging
        {
            get => _isDalamudChannelStaging;
            set
            {
                if (SetProperty(ref _isDalamudChannelStaging, value))
                    OnPropertyChanged(nameof(IsStagingKeyVisible));
            }
        }

        public bool IsStagingKeyVisible => IsDalamudChannelStaging;

        public string DalamudBetaKey
        {
            get => _dalamudBetaKey;
            set => SetProperty(ref _dalamudBetaKey, value);
        }

        public decimal? DalamudInjectionDelay
        {
            get => _dalamudInjectionDelay;
            set => SetProperty(ref _dalamudInjectionDelay, value);
        }

        public bool IsDalamudLoadMethodEntryPoint
        {
            get => _isDalamudLoadMethodEntryPoint;
            set => SetProperty(ref _isDalamudLoadMethodEntryPoint, value);
        }

        public bool IsDalamudLoadMethodDllInject
        {
            get => _isDalamudLoadMethodDllInject;
            set => SetProperty(ref _isDalamudLoadMethodDllInject, value);
        }

        public decimal? SpeedLimit
        {
            get => _speedLimit;
            set => SetProperty(ref _speedLimit, value);
        }

        public bool IsLanguageNoticeVisible
        {
            get => _isLanguageNoticeVisible;
            set => SetProperty(ref _isLanguageNoticeVisible, value);
        }

        public string GamePathSafeguardText
        {
            get => _gamePathSafeguardText;
            private set => SetProperty(ref _gamePathSafeguardText, value);
        }

        public bool IsGamePathSafeguardVisible
        {
            get => _isGamePathSafeguardVisible;
            private set => SetProperty(ref _isGamePathSafeguardVisible, value);
        }

        public string VersionText
        {
            get => _versionText;
            private set => SetProperty(ref _versionText, value);
        }

        public bool HasUnsavedChanges
        {
            get => _hasUnsavedChanges;
            private set => SetProperty(ref _hasUnsavedChanges, value);
        }

        protected override void OnPropertyChanged(PropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);

            if (_isLoading || e.PropertyName == nameof(HasUnsavedChanges))
                return;

            RefreshHasUnsavedChanges();
        }

        public void Load()
        {
            var settings = Settings;
            if (settings == null)
            {
                _savedSettingsSnapshot = null;
                HasUnsavedChanges = false;
                return;
            }

            _isLoading = true;
            try
            {
                CompatibilityToolPath = settings.CompatibilityToolPath;
                if (settings.GamePath != null)
                    GamePath = settings.GamePath.FullName;

                if (settings.PatchPath is { Exists: false })
                    settings.PatchPath = null;

                settings.PatchPath ??= new DirectoryInfo(Path.Combine(Paths.RoamingPath, "patches"));

                if (settings.PatchPath != null)
                    PatchPath = settings.PatchPath.FullName;

                SelectedClientLanguageIndex = (int)settings.Language.GetValueOrDefault(ClientLanguage.English);
                SelectedLauncherLanguageIndex = (int)settings.LauncherLanguage.GetValueOrDefault(LauncherLanguage.English);
                IsLanguageNoticeVisible = false;

                var storedAddons = settings.AddonList ??= new List<AddonEntry>();
                AddonList.Clear();
                foreach (var entry in storedAddons)
                    AddonList.Add(entry);
                SelectedAddon = null;

                AskBeforePatching = settings.AskBeforePatchInstall == true;
                KeepPatches = settings.KeepPatches == true;
                SelectedPatchAcquisitionMethodIndex = (int)settings.PatchAcquisitionMethod.GetValueOrDefault(AcquisitionMethod.Aria);
                AutoStartSteam = settings.AutoStartSteam == true;

                DalamudInjectionDelay = settings.DalamudInjectionDelayMs;

                IsDalamudLoadMethodDllInject = settings.InGameAddonLoadMethod == DalamudLoadMethod.DllInject;
                IsDalamudLoadMethodEntryPoint = !IsDalamudLoadMethodDllInject;

                var dalamudSettings = DalamudSettings.GetSettings(new DirectoryInfo(Paths.RoamingPath));
                if (DalamudSettings.IsStagingChannel(dalamudSettings.DalamudBetaKind))
                {
                    IsDalamudChannelStaging = true;
                    IsDalamudChannelBeta = false;
                    IsDalamudChannelRelease = false;
                }
                else if (DalamudSettings.IsCanaryChannel(dalamudSettings.DalamudBetaKind))
                {
                    IsDalamudChannelStaging = false;
                    IsDalamudChannelBeta = true;
                    IsDalamudChannelRelease = false;
                }
                else
                {
                    IsDalamudChannelStaging = false;
                    IsDalamudChannelBeta = false;
                    IsDalamudChannelRelease = true;
                }

                DalamudBetaKey = dalamudSettings.DalamudBetaKey ?? string.Empty;

                EnableDalamud = settings.InGameAddonEnabled;
                OtpServerEnabled = settings.OtpServerEnabled;
                AdditionalLaunchArgs = settings.AdditionalLaunchArgs;
                SelectedDpiAwarenessIndex = (int)settings.DpiAwareness.GetValueOrDefault(DpiAwareness.Unaware);

                VersionText = $"XIVLauncher - v{AppUtil.GetAssemblyVersion()} - {AppUtil.GetGitHash()} - {Environment.Version}";

                SpeedLimit = (decimal)settings.SpeedLimitBytes / BytesToMb;
                IsFreeTrial = settings.IsFt == true;
                SelectedCredTypeIndex = (int)AppServices.Platform.GetCredentialType(settings.CredType);
                SelectedUiStyleIndex = (int)settings.UiStyle.GetValueOrDefault(LauncherUiStyle.Classic);
                SelectedModernThemeModeIndex = (int)settings.ModernThemeMode.GetValueOrDefault(ModernThemeMode.Dark);
                SelectedModernAccentColor = NormalizeModernAccentColor(settings.ModernAccentColor);
                SelectedModernWallpaperIndex = NormalizeWallpaperIndex(settings.ModernWallpaperIndex);
                ModernCustomWallpaperPath = settings.ModernCustomWallpaperPath;
                IsModernNoticeListExpanded = settings.ModernNoticeListExpanded == true;
                SelectedModernNoticePositionIndex = (int)NormalizeModernNoticePosition(settings.ModernNoticePosition);

                UpdateGamePathSafeguard();
            }
            finally
            {
                _isLoading = false;
                CaptureSettingsSnapshot();
            }
        }

        private sealed record SettingsSnapshot
        {
            public string CompatibilityToolPath { get; init; }
            public string GamePath { get; init; }
            public string PatchPath { get; init; }
            public int SelectedClientLanguageIndex { get; init; }
            public int SelectedLauncherLanguageIndex { get; init; }
            public bool AskBeforePatching { get; init; }
            public bool KeepPatches { get; init; }
            public int SelectedPatchAcquisitionMethodIndex { get; init; }
            public bool AutoStartSteam { get; init; }
            public bool EnableDalamud { get; init; }
            public decimal? DalamudInjectionDelay { get; init; }
            public bool IsDalamudLoadMethodEntryPoint { get; init; }
            public bool IsDalamudLoadMethodDllInject { get; init; }
            public string DalamudUpdateChannel { get; init; }
            public string DalamudStagingKey { get; init; }
            public bool OtpServerEnabled { get; init; }
            public string AdditionalLaunchArgs { get; init; }
            public int SelectedDpiAwarenessIndex { get; init; }
            public long SpeedLimitBytes { get; init; }
            public bool IsFreeTrial { get; init; }
            public int SelectedCredTypeIndex { get; init; }
            public LauncherUiStyle UiStyle { get; init; }
            public ModernThemeMode ModernThemeMode { get; init; }
            public string ModernAccentColor { get; init; }
            public int ModernWallpaperIndex { get; init; }
            public string ModernCustomWallpaperPath { get; init; }
            public bool ModernNoticeListExpanded { get; init; }
            public ModernNoticePosition ModernNoticePosition { get; init; }
        }

        private SettingsSnapshot CreateSettingsSnapshot() => new()
        {
            CompatibilityToolPath = HasGameRuntime ? CompatibilityToolPath?.Trim() ?? string.Empty : string.Empty,
            GamePath = GamePath ?? string.Empty,
            PatchPath = PatchPath ?? string.Empty,
            SelectedClientLanguageIndex = SelectedClientLanguageIndex,
            SelectedLauncherLanguageIndex = SelectedLauncherLanguageIndex,
            AskBeforePatching = AskBeforePatching,
            KeepPatches = KeepPatches,
            SelectedPatchAcquisitionMethodIndex = SelectedPatchAcquisitionMethodIndex,
            AutoStartSteam = AutoStartSteam,
            EnableDalamud = EnableDalamud,
            DalamudInjectionDelay = DalamudInjectionDelay,
            IsDalamudLoadMethodEntryPoint = IsDalamudLoadMethodEntryPoint,
            IsDalamudLoadMethodDllInject = IsDalamudLoadMethodDllInject,
            DalamudUpdateChannel = GetSelectedDalamudUpdateChannel(),
            DalamudStagingKey = GetStagingKeyOrNull(DalamudBetaKey) ?? string.Empty,
            OtpServerEnabled = OtpServerEnabled,
            AdditionalLaunchArgs = AdditionalLaunchArgs ?? string.Empty,
            SelectedDpiAwarenessIndex = SelectedDpiAwarenessIndex,
            SpeedLimitBytes = (long)((SpeedLimit ?? 0m) * BytesToMb),
            IsFreeTrial = IsFreeTrial,
            SelectedCredTypeIndex = IsWindows ? SelectedCredTypeIndex : 0,
            UiStyle = SelectedUiStyleIndex == (int)LauncherUiStyle.Modern ? LauncherUiStyle.Modern : LauncherUiStyle.Classic,
            ModernThemeMode = SelectedModernThemeModeIndex == (int)ModernThemeMode.Light ? ModernThemeMode.Light : ModernThemeMode.Dark,
            ModernAccentColor = NormalizeModernAccentColor(SelectedModernAccentColor),
            ModernWallpaperIndex = NormalizeWallpaperIndex(SelectedModernWallpaperIndex),
            ModernCustomWallpaperPath = string.IsNullOrWhiteSpace(ModernCustomWallpaperPath) ? string.Empty : ModernCustomWallpaperPath.Trim(),
            ModernNoticeListExpanded = IsModernNoticeListExpanded,
            ModernNoticePosition = NormalizeModernNoticePosition((ModernNoticePosition)SelectedModernNoticePositionIndex),
        };

        private void CaptureSettingsSnapshot()
        {
            _savedSettingsSnapshot = CreateSettingsSnapshot();
            RefreshHasUnsavedChanges();
        }

        private void RefreshHasUnsavedChanges()
        {
            HasUnsavedChanges = _savedSettingsSnapshot != null && !_savedSettingsSnapshot.Equals(CreateSettingsSnapshot());
        }

        public async Task SaveAsync()
        {
            var emptyGamePath = string.IsNullOrWhiteSpace(GamePath);
            if (emptyGamePath || !GameHelpers.LetChoosePath(GamePath))
            {
                var message = emptyGamePath ? Loc.Localize("GamePathEmptyError", "Please select a game path.") : GamePathSafeguardLoc;
                DialogService.Show(message, "XIVLauncherCN", DialogButtons.OK, DialogIcon.Error);
                return;
            }

            if (GamePath == PatchPath)
            {
                DialogService.Show(
                    Loc.Localize("SettingsGamePatchPathError", "Game and patch download paths cannot be the same.\nPlease make sure to choose distinct game and patch download paths."),
                    "XIVLauncher Error",
                    DialogButtons.OK,
                    DialogIcon.Error);
                return;
            }

            var selectedDalamudChannel = GetSelectedDalamudUpdateChannel();
            var selectedDalamudStagingKey = GetStagingKeyOrNull(DalamudBetaKey);

            if (DalamudSettings.IsStagingChannel(selectedDalamudChannel) && string.IsNullOrWhiteSpace(selectedDalamudStagingKey))
            {
                DialogService.Show(
                    Loc.Localize("DalamudStagingKeyRequired", "Please enter a staging key."),
                    "XIVLauncherCN",
                    DialogButtons.OK,
                    DialogIcon.Error);
                return;
            }

            LastSaveChangedHeadlinesSource = false;
            var settings = Settings;
            if (settings != null)
            {
                // 在修改任何持久化设置（尤其是 CredType）之前先校验并复制自定义壁纸，
                // 避免壁纸失败提前返回导致配置部分写入或跳过凭据迁移。
                string persistedCustomWallpaperPath = null;
                if (!string.IsNullOrWhiteSpace(ModernCustomWallpaperPath))
                {
                    if (!TryPersistCustomWallpaper(ModernCustomWallpaperPath, out persistedCustomWallpaperPath, out var copyError))
                    {
                        DialogService.Show(
                            $"保存自定义壁纸失败：{copyError}",
                            "XIVLauncher Error",
                            DialogButtons.OK,
                            DialogIcon.Error);
                        return;
                    }
                }

                var previousClientLang = settings.Language;
                var previousLauncherLang = settings.LauncherLanguage;

                // 使用批量更新作用域，把 20+ 项设置变更合并为单次磁盘写入
                using (settings.BeginBatchUpdate())
                {
                    if (HasGameRuntime)
                        settings.CompatibilityToolPath = CompatibilityToolPath?.Trim() ?? string.Empty;
                    settings.GamePath = !string.IsNullOrEmpty(GamePath) ? new DirectoryInfo(GamePath) : null;
                    settings.PatchPath = !string.IsNullOrEmpty(PatchPath) ? new DirectoryInfo(PatchPath) : null;

                    settings.Language = (ClientLanguage)SelectedClientLanguageIndex;

                    // Keep the notice visible if LauncherLanguage has changed
                    if (settings.LauncherLanguage == (LauncherLanguage)SelectedLauncherLanguageIndex)
                        IsLanguageNoticeVisible = false;
                    settings.LauncherLanguage = (LauncherLanguage)SelectedLauncherLanguageIndex;

                    settings.AddonList = AddonList.ToList();
                    settings.AskBeforePatchInstall = AskBeforePatching;
                    settings.KeepPatches = KeepPatches;
                    settings.PatchAcquisitionMethod = (AcquisitionMethod)SelectedPatchAcquisitionMethodIndex;
                    settings.AutoStartSteam = AutoStartSteam;

                    settings.InGameAddonEnabled = EnableDalamud;

                    if (DalamudInjectionDelay.HasValue)
                        settings.DalamudInjectionDelayMs = DalamudInjectionDelay.Value;

                    settings.InGameAddonLoadMethod = IsDalamudLoadMethodDllInject
                        ? DalamudLoadMethod.DllInject
                        : DalamudLoadMethod.EntryPoint;

                    var currentDalamudSettings = DalamudSettings.GetSettings(new DirectoryInfo(Paths.RoamingPath));
                    var currentDalamudChannel = currentDalamudSettings.DalamudBetaKind;
                    var currentDalamudStagingKey = GetStagingKeyOrNull(currentDalamudSettings.DalamudBetaKey);

                    DalamudSettings.SaveUpdateChannel(new DirectoryInfo(Paths.RoamingPath), selectedDalamudChannel, selectedDalamudStagingKey);

                    if (currentDalamudChannel != selectedDalamudChannel || currentDalamudStagingKey != selectedDalamudStagingKey)
                        LauncherAppState.DalamudUpdater?.Run(Updates.HaveFeatureFlag(Updates.LeaseFeatureFlags.ForceProxyDalamudAndAssets));

                    settings.OtpServerEnabled = OtpServerEnabled;
                    settings.AdditionalLaunchArgs = AdditionalLaunchArgs;
                    settings.DpiAwareness = (DpiAwareness)SelectedDpiAwarenessIndex;
                    settings.SpeedLimitBytes = (long)((SpeedLimit ?? 0m) * BytesToMb);
                    settings.IsFt = IsFreeTrial;
                    if (IsWindows)
                        settings.CredType = (CredType)SelectedCredTypeIndex;
                    settings.UiStyle = SelectedUiStyleIndex == (int)LauncherUiStyle.Modern
                        ? LauncherUiStyle.Modern
                        : LauncherUiStyle.Classic;
                    settings.ModernThemeMode = SelectedModernThemeModeIndex == (int)ModernThemeMode.Light
                        ? ModernThemeMode.Light
                        : ModernThemeMode.Dark;
                    settings.ModernAccentColor = NormalizeModernAccentColor(SelectedModernAccentColor);
                    settings.ModernWallpaperIndex = NormalizeWallpaperIndex(SelectedModernWallpaperIndex);
                    settings.ModernNoticeListExpanded = IsModernNoticeListExpanded;
                    settings.ModernNoticePosition = NormalizeModernNoticePosition((ModernNoticePosition)SelectedModernNoticePositionIndex);

                    if (persistedCustomWallpaperPath == null)
                    {
                        settings.ModernCustomWallpaperPath = null;
                    }
                    else
                    {
                        ModernCustomWallpaperPath = persistedCustomWallpaperPath;
                        settings.ModernCustomWallpaperPath = persistedCustomWallpaperPath;
                    }
                }

                LastSaveChangedHeadlinesSource =
                    previousClientLang != settings.Language
                    || previousLauncherLang != settings.LauncherLanguage;

                if (IsWindows && AccountManager != null)
                {
                    try
                    {
                        await AccountManager.ChangeCredTypeAsync(settings.CredType);
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "Failed to change credential type");
                        DialogService.Show(ex.Message, "XIVLauncher Error", DialogButtons.OK, DialogIcon.Error);
                    }
                }
            }

            CaptureSettingsSnapshot();
            SettingsDismissedRequested?.Invoke(this, EventArgs.Empty);
        }

        private string GetSelectedDalamudUpdateChannel()
        {
            if (IsDalamudChannelStaging)
                return DalamudSettings.StagingChannel;

            if (IsDalamudChannelBeta)
                return DalamudSettings.CanaryChannel;

            return DalamudSettings.ReleaseChannel;
        }

        private static string GetStagingKeyOrNull(string stagingKey)
        {
            return string.IsNullOrWhiteSpace(stagingKey) ? null : stagingKey.Trim();
        }

        private static string NormalizeModernAccentColor(string? accentColor) =>
            ModernAccentColors.Normalize(accentColor);

        private static int NormalizeWallpaperIndex(int? index)
        {
            var value = index.GetValueOrDefault(11);
            return value is >= 1 and <= 12 ? value : 11;
        }

        private static ModernNoticePosition NormalizeModernNoticePosition(ModernNoticePosition? position)
        {
            var value = position.GetValueOrDefault(ModernNoticePosition.TopLeft);
            return Enum.IsDefined(typeof(ModernNoticePosition), value) ? value : ModernNoticePosition.TopLeft;
        }

        private static bool TryPersistCustomWallpaper(string sourcePath, out string persistedPath, out string errorMessage)
        {
            persistedPath = null;
            errorMessage = null;

            try
            {
                var fullSource = Path.GetFullPath(sourcePath.Trim());
                if (!File.Exists(fullSource))
                {
                    errorMessage = "所选图片文件不存在。";
                    return false;
                }

                var wallpaperDir = Path.Combine(Paths.RoamingPath, "modern_wallpapers");
                Directory.CreateDirectory(wallpaperDir);

                var extension = Path.GetExtension(fullSource);
                if (string.IsNullOrWhiteSpace(extension))
                    extension = ".png";

                var targetPath = Path.GetFullPath(Path.Combine(wallpaperDir, $"custom_wallpaper{extension.ToLowerInvariant()}"));

                // 若当前已指向托管目录内的同一文件则无需重复拷贝
                if (!string.Equals(fullSource, targetPath, StringComparison.OrdinalIgnoreCase))
                {
                    var previousWriteTimeUtc = File.Exists(targetPath)
                        ? File.GetLastWriteTimeUtc(targetPath)
                        : (DateTime?)null;

                    File.Copy(fullSource, targetPath, overwrite: true);

                    // File.Copy 会保留源文件的修改时间；覆盖同名文件时确保时间戳推进，避免两张图片恰好同时间戳同大小导致缓存键碰撞
                    if (previousWriteTimeUtc.HasValue && File.GetLastWriteTimeUtc(targetPath) == previousWriteTimeUtc.Value)
                    {
                        var nowUtc = DateTime.UtcNow;
                        var nextWriteTimeUtc = nowUtc > previousWriteTimeUtc.Value
                            ? nowUtc
                            : previousWriteTimeUtc.Value.AddTicks(TimeSpan.TicksPerMillisecond);
                        File.SetLastWriteTimeUtc(targetPath, nextWriteTimeUtc);
                    }
                }

                persistedPath = targetPath;
                return true;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "复制自定义壁纸文件失败: {SourcePath}", sourcePath);
                errorMessage = ex.Message;
                return false;
            }
        }

        private void UpdateGamePathSafeguard()
        {
            var isBootOrGame = false;
            var mightBeNonInternationalVersion = false;

            try
            {
                isBootOrGame = !GameHelpers.LetChoosePath(GamePath);
                mightBeNonInternationalVersion = GameHelpers.CanMightNotBeInternationalClient(GamePath);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Could not check game path");
            }

            if (isBootOrGame)
            {
                GamePathSafeguardText = GamePathSafeguardLoc;
                IsGamePathSafeguardVisible = true;
            }
            else if (mightBeNonInternationalVersion && Settings?.Language != ClientLanguage.ChineseSimplified)
            {
                GamePathSafeguardText = GamePathSafeguardRegionLoc;
                IsGamePathSafeguardVisible = true;
            }
            else
            {
                IsGamePathSafeguardVisible = false;
            }
        }

        private void CheckDalamudCompatibility()
        {
            try
            {
                if (!string.IsNullOrEmpty(GamePath) &&
                    GameHelpers.IsValidGamePath(GamePath) &&
                    !DalamudLauncher.CanRunDalamud(new DirectoryInfo(GamePath), new DirectoryInfo(Paths.RoamingPath), Settings?.DalamudRolloutBucket))
                {
                    DialogService.Show(
                        Loc.Localize("DalamudIncompatible", "Dalamud was not yet updated for your current game version.\nThis is common after patches, so please be patient or ask on the Discord for a status update!"),
                        "XIVLauncherCN",
                        DialogButtons.OK,
                        DialogIcon.Information);
                }
            }
            catch (Exception exc)
            {
                DialogService.Show(
                    Loc.Localize("DalamudCompatCheckFailed",
                        "Could not contact the server to get the current compatible game version for Dalamud. This might mean that your .NET installation is too old.\nPlease check the Discord for more information."),
                    "XIVLauncherCN Problem",
                    DialogButtons.OK,
                    DialogIcon.Error);

                Log.Error(exc, "Couldn't check dalamud compatibility.");
            }
        }

        private async Task AddAddonAsync()
        {
            var result = await WindowService.ShowGenericAddonSetupAsync();
            if (result != null && !string.IsNullOrEmpty(result.Path))
            {
                AddonList.Add(new AddonEntry
                {
                    IsEnabled = true,
                    Addon = result
                });
                PersistAddonList();
            }
        }

        private async Task EditAddonAsync(AddonEntry entry)
        {
            entry ??= SelectedAddon;
            if (entry?.Addon is not GenericAddon genericAddon)
                return;

            var index = AddonList.IndexOf(entry);
            if (index < 0)
                return;

            var result = await WindowService.ShowGenericAddonSetupAsync(genericAddon);
            if (result != null)
            {
                var updated = new AddonEntry
                {
                    IsEnabled = entry.IsEnabled,
                    Addon = result
                };
                AddonList[index] = updated;
                SelectedAddon = updated;
                PersistAddonList();
            }
        }

        private void RemoveAddon()
        {
            if (SelectedAddon == null)
                return;

            AddonList.Remove(SelectedAddon);
            SelectedAddon = null;
            PersistAddonList();
        }

        private void PersistAddonList()
        {
            if (Settings != null)
                Settings.AddonList = AddonList.ToList();
        }

        private async Task RunIntegrityCheckAsync()
        {
            if (string.IsNullOrEmpty(GamePath))
                return;

            var gamePath = new DirectoryInfo(GamePath);

            if (Repository.Ffxiv.IsBaseVer(gamePath))
            {
                DialogService.Show(
                    Loc.Localize("IntegrityCheckBase", "The game is not installed to the path you specified.\nPlease install the game before running an integrity check."),
                    "XIVLauncherCN");
                return;
            }

            var progressWindow = WindowService.CreateIntegrityCheckProgress();
            var progress = new Progress<IntegrityCheck.IntegrityCheckProgress>(checkProgress =>
                progressWindow.UpdateProgress(checkProgress));

            progressWindow.Show();

            (IntegrityCheck.CompareResult compareResult, string report) result;
            try
            {
                var checkResult = await Task.Run(() => IntegrityCheck.CompareIntegrityAsync(progress, gamePath));
                result = (checkResult.compareResult, checkResult.report);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Integrity check failed");
                DialogService.Show(ex.Message, "XIVLauncherCN", DialogButtons.OK, DialogIcon.Error);
                return;
            }
            finally
            {
                progressWindow.Close();
            }

            var saveIntegrityPath = Path.Combine(Paths.RoamingPath, "integrityreport.txt");
#if DEBUG
            Log.Information("Saving integrity to " + saveIntegrityPath);
#endif
            File.WriteAllText(saveIntegrityPath, result.report);

            switch (result.compareResult)
            {
                case IntegrityCheck.CompareResult.ReferenceNotFound:
                    DialogService.Show(
                        Loc.Localize("IntegrityCheckImpossible",
                            "There is no reference report yet for this game version. Please try again later."),
                        "XIVLauncherCN",
                        DialogButtons.OK,
                        DialogIcon.Information);
                    break;

                case IntegrityCheck.CompareResult.ReferenceFetchFailure:
                    DialogService.Show(
                        Loc.Localize("IntegrityCheckNetworkError",
                            "Failed to download reference files for checking integrity. Check your internet connection and try again."),
                        "XIVLauncherCN",
                        DialogButtons.OK,
                        DialogIcon.Error);
                    break;

                case IntegrityCheck.CompareResult.Invalid:
                    DialogService.Show(
                        Loc.Localize("IntegrityCheckFailed",
                            "Some game files seem to be modified or corrupted. \n\nIf you use TexTools mods, this is an expected result.\n\nIf you do not use mods, choose \"Repair game files\" in XIVLauncher."),
                        "XIVLauncherCN",
                        DialogButtons.OK,
                        DialogIcon.Warning,
                        showReportLinks: true);
                    break;

                case IntegrityCheck.CompareResult.Valid:
                    DialogService.Show(
                        Loc.Localize("IntegrityCheckValid", "Your game install seems to be valid."),
                        "XIVLauncherCN",
                        DialogButtons.OK,
                        DialogIcon.Information);
                    break;
            }
        }

        private void OpenPluginsFolder()
        {
            var pluginsPath = Path.Combine(Paths.RoamingPath, "installedPlugins");

            try
            {
                Directory.CreateDirectory(pluginsPath);
                ShellService.OpenFolder(pluginsPath);
            }
            catch (Exception ex)
            {
                var error = $"Could not open the plugins folder! {pluginsPath}";
                DialogService.Show(error, "XIVLauncher Error", DialogButtons.OK, DialogIcon.Error);
                Log.Error(ex, error);
            }
        }

        private void OpenGitHub()
        {
            ShellService.OpenUrl(LauncherAppState.REPO_URL);
        }

        private void OpenFaq()
        {
            ShellService.OpenUrl("https://ottercorp.github.io/faq");
        }

        private void OpenQQChannel()
        {
            ShellService.OpenUrl("https://qun.qq.com/qqweb/qunpro/share?inviteCode=CZtWN");
        }

        private void OpenBackupTool()
        {
            if (string.IsNullOrEmpty(GamePath))
                return;

            ShellService.OpenFolder(Path.Combine(GamePath, "boot", "ffxivconfig64.exe"));
        }

        private void StartOriginalLauncher()
        {
            var isSteam = DialogService.Show(
                Loc.Localize("LaunchAsSteam", "Launch as a steam user?"),
                "XIVLauncherCN",
                DialogButtons.YesNo,
                DialogIcon.Question) == DialogResult.Yes;

            GameHelpers.StartOfficialLauncher(Settings?.GamePath, isSteam, Settings?.IsFt.GetValueOrDefault(false) ?? false);
        }

        private void OpenLicense()
        {
            ShellService.OpenFolder(Path.Combine(Paths.ResourcesPath, "LICENSE.txt"));
        }

        private void OpenI18n()
        {
            ShellService.OpenUrl("https://crowdin.com/project/ffxivquicklauncher");
        }

        private void OpenOtpLearnMore()
        {
            ShellService.OpenUrl("https://goatcorp.github.io/faq/mobile_otp");
        }

        private async Task OpenFirstTimeSetupAsync()
        {
            var wasCompleted = await WindowService.ShowFirstTimeSetupAsync();
            Log.Debug($"WasCompleted: {wasCompleted}");
            Load();
        }

        private Task OpenAdvancedSettingsAsync()
        {
            return WindowService.ShowAdvancedSettingsAsync();
        }

        private Task ShowChangelogAsync()
        {
            return WindowService.ShowChangelogAsync();
        }

        private async Task HandleLogoClickAsync()
        {
#if DEBUG
            var result = DialogService.Show(
                "Yes: FTS\nNo: Save troubleshooting\nCancel: Cancel",
                "XIVLauncher Expert Debugging Interface",
                DialogButtons.YesNoCancel,
                DialogIcon.Question,
                showHelpLinks: false,
                showDiscordLink: false);

            switch (result)
            {
                case DialogResult.Yes:
                    await OpenFirstTimeSetupAsync();
                    break;
                case DialogResult.No:
                    try
                    {
                        await PackGenerator.PackAndShowMessageAsync(DialogService, ShellService);
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "Failed to pack troubleshooting data");
                    }
                    break;
                case DialogResult.Cancel:
                case DialogResult.None:
                    return;
            }
#else
            if (_hasTriggeredLogo)
                return;

            try
            {
                var packPath = await PackGenerator.SavePackAsync();
                ShellService.RevealFile(packPath);
                _hasTriggeredLogo = true;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to save troubleshooting pack");
            }
#endif
        }

        private void SetupLoc()
        {
            OpenPluginsFolderLoc = Loc.Localize("OpenPluginsFolder", "Open Plugins Folder");
            SaveSettingsLoc = Loc.Localize("SaveSettings", "Save Settings");

            SettingsGameLoc = Loc.Localize("SettingsGame", "Game");
            GamePathLoc = Loc.Localize("ChooseGamePath",
                "Please select the folder your game is installed in.\r\nIt should contain the folders \"game\" and \"boot\".");
            GamePathSafeguardLoc = Loc.Localize("GamePathSafeguardError",
                "Please do not select the \"game\" or \"boot\" folder of your game installation, and choose the folder that contains these instead.");
            GamePathSafeguardRegionLoc = Loc.Localize("GamePathSafeguardRegionWarningCN",
                "XIVLauncherCN only support Chinese version of the game. Make sure this path indeed is for the Chinese version.");
            SteamCheckBoxLoc = Loc.Localize("FirstTimeSteamCheckBox", "Enable Steam integration");
            OtpServerCheckBoxLoc = Loc.Localize("OtpServerCheckBox", "Enable XL Authenticator app/OTP macro support");
            OtpServerTooltipLoc = Loc.Localize("OtpServerTooltip", "This will allow you to send your OTP code to XIVLauncher directly from your phone.\nClick \"Learn more\" to see how to set this up.");
            LearnMoreLoc = Loc.Localize("LearnMore", "Learn More");
            OtpLearnMoreTooltipLoc = Loc.Localize("OtpLearnMoreTooltipLoc", "Open a guide in your web browser.");
            AdditionalArgumentsLoc = Loc.Localize("AdditionalArguments", "Additional launch arguments");
            ChooseDpiAwarenessLoc = Loc.Localize("ChooseDpiAwareness", "Game DPI Awareness");
            DpiAwarenessAwareLoc = Loc.Localize("DpiAwarenessAware", "Aware");
            DpiAwarenessUnawareLoc = Loc.Localize("DpiAwarenessUnaware", "Unaware");
            ChooseDpiAwarenessHintLoc = Loc.Localize("ChooseDpiAwarenessHint", "If game scaling appears wrong when using XIVLauncher, please attempt changing this setting.");
            RunIntegrityCheckLoc = Loc.Localize("RunIntegrityCheck", "Run integrity check");
            RunIntegrityCheckTooltipLoc =
                Loc.Localize("RunIntegrityCheckTooltip", "Run integrity check on game files.");
            AutoStartSteamLoc = Loc.Localize("AutoStartSteam", "Start Steam when starting XIVLauncher");
            AutoStartSteamTooltipLoc = Loc.Localize("AutoStartSteamTooltip", "Whenever you open XIVLauncher, it will check if Steam is running and start it if it isn't.\nYou will automatically show as \"Playing\" on Steam.");

            SettingsGameSettingsLoc = Loc.Localize("SettingsGameSettings", "Game Settings");
            ChooseLanguageLoc = Loc.Localize("ChooseLanguage", "Please select which language you want to load the game with.");
            ChooseLauncherLanguageLoc = Loc.Localize("ChooseLauncherLanguage", "Please select the launcher language, requires a restart.");
            LauncherLanguageHelpCtaLoc = Loc.Localize("LauncherLanguageHelpCtaLoc",
                "Notice any mistakes? You can help out translating the launcher! Just click here!");
            LauncherLanguageNoticeLoc = Loc.Localize("LauncherLanguageNotice", "A restart is required to apply the launcher language setting.");

            SettingsAutoLaunchLoc = Loc.Localize("SettingsAutoLaunch", "Auto-Launch");
            AutoLaunchHintLoc = Loc.Localize("AutoLaunchHint",
                "These are applications that are started as soon as the game has started.");
            RemoveLoc = Loc.Localize("Remove", "Remove");
            AddNewLoc = Loc.Localize("AddNew", "Add new");
            AutoLaunchAddNewToolTipLoc =
                Loc.Localize("AutoLaunchAddNewToolTip", "Add a new Auto-Start entry that allows you to launch any program.");

            SettingsInGameLoc = Loc.Localize("SettingsInGame", "Dalamud");
            InGameAddonDescriptionLoc = Loc.Localize("InGameAddonDescription",
                "These options affect the XIVLauncher in-game features, provided by Dalamud. These features will be automatically\r\nenabled if you are running the DirectX 11 version of the game, the version of the game is\r\ncompatible, and the checkbox below is ticked.");
            InGameAddonCommandHintLoc = Loc.Localize("InGameAddonCommandHint",
                "When enabled, type \"/xlhelp\" in-game to see other available commands.");
            InGameAddonEnabledCheckBoxLoc = Loc.Localize("InGameAddonEnabledCheckBox", "Enable Dalamud");
            InGameAddonUpdateChannelLoc = Loc.Localize("InGameAddonUpdateChannelLoc", "Dalamud update channel");
            InGameAddonUpdateChannelReleaseLoc = Loc.Localize("InGameAddonUpdateChannelReleaseLoc", "Release");
            InGameAddonUpdateChannelBetaLoc = Loc.Localize("InGameAddonUpdateChannelBetaLoc", "Beta");
            InGameAddonUpdateChannelStagingLoc = Loc.Localize("InGameAddonUpdateChannelStagingLoc", "Staging");
            InGameAddonUpdateChannelReleaseDescriptionLoc = Loc.Localize("InGameAddonUpdateChannelReleaseDescriptionLoc", "Use the release update channel.");
            InGameAddonUpdateChannelBetaDescriptionLoc = Loc.Localize("InGameAddonUpdateChannelBetaDescriptionLoc", "Use the beta update channel to get updates earlier. It may contain bugs, cause plugin incompatibilities, or crash the game.");
            InGameAddonUpdateChannelStagingDescriptionLoc = Loc.Localize("InGameAddonUpdateChannelStagingDescriptionLoc", "Use the staging update channel. It may contain unfinished features and many bugs, and can easily crash the game.");
            InGameAddonUpdateChannelStagingKeyLoc = Loc.Localize("InGameAddonUpdateChannelStagingKeyLoc", "Key");
            InGameAddonUpdateChannelStagingKeyDescriptionLoc = Loc.Localize("InGameAddonUpdateChannelStagingKeyDescriptionLoc", "Enter a test key when using the staging channel.");
            InGameAddonChatSettingsLoc = Loc.Localize("ChatSettings", "Chat settings");
            InGameAddonDiscordBotTokenLoc = Loc.Localize("DiscordBotToken", "Discord Bot Token");
            InGameAddonHowLoc = Loc.Localize("HowToHint", "How do I set this up?");
            InGameAddonAddChatChannelLoc = Loc.Localize("AddChatChannel", "Add chat channel");
            InGameAddonSetCfChannelLoc = Loc.Localize("InGameAddonSetCfChannel", "Set Duty Finder notification channel");
            InGameAddonSetRouletteChannelLoc = Loc.Localize("InGameAddonSetRouletteChannel", "Set Roulette Bonus notification channel");
            InGameAddonSetRetainerChannelLoc = Loc.Localize("InGameAddonSetRetainerChannel", "Set retainer sale channel");
            InGameAddonChatDelayLoc = Loc.Localize("InGameAddonChatDelay", "Chat Post Delay");
            InGameAddonChatDelayDescriptionLoc = Loc.Localize("InGameAddonChatDelayDescription",
                "Check for recently sent messages to avoid duplicates.\r\nThis allows for multiple users to use the same channel as a chat log.\r\nPlease set an appropriate delay in milliseconds below(e.g. 1000).");
            InGameAddonInjectionDelayLoc = Loc.Localize("InGameAddonInjectionDelayLoc", "Addon Injection Delay");
            InGameAddonInjectionDelayDescriptionLoc = Loc.Localize("InGameAddonInjectionDelayDescriptionLoc",
                "Delay the injection of the in-game addon. This allows you to hide it from e.g. OBS and Discord, since they will inject before it does.");

            InGameAddonLoadMethodLoc = Loc.Localize("InGameAddonLoadMethodLoc",
                "Choose how to load Dalamud.");
            InGameAddonLoadMethodEntryPointLoc = Loc.Localize("InGameAddonLoadMethodEntryPointLoc",
                "New: improves compatibility with certain other software and plugins that need to load early.");
            InGameAddonLoadMethodDllInjectLoc = Loc.Localize("InGameAddonLoadMethodDllInjectLoc",
                "Legacy: old version of the Dalamud injection system that may be more stable.");
            InGameAddonLoadMethodEntryPointDescriptionLoc = Loc.Localize("InGameAddonLoadMethodEntryPointDescriptionLoc",
                "This method uses Entry-Point rewriting to load Dalamud, which may be more compatible with certain other software, like anti-virus tools.");
            InGameAddonLoadMethodDllInjectDescriptionLoc = Loc.Localize("InGameAddonLoadMethodDllInjectDescriptionLoc",
                "This method loads Dalamud via DLL-injection, which may be more stable on certain systems.");

            UniversalisHintLoc = Loc.Localize("UniversalisHint",
                "Market board data provided in cooperation with Universalis.");
            UniversalisOptOutLoc = Loc.Localize("UniversalisOptOut",
                "Opt-out of contributing anonymously to crowd-sourced market board information");

            PluginsDescriptionLoc = Loc.Localize("PluginsDescriptionLoc",
                "These are the plugins that are currently available installed on your machine.");
            PluginsToggleLoc = Loc.Localize("Toggle", "Toggle");
            PluginsDeleteLoc = Loc.Localize("Delete", "Delete");
            PluginsInstallHintLoc =
                Loc.Localize("PluginsInstallHint", "Choose \"Plugin Installer\" or use the /xlplugins command in-game to install more plugins.");

            SettingsPatchingLoc = Loc.Localize("SettingsPatching", "Patching");
            AskBeforePatchLoc = Loc.Localize("AskBeforePatch", "Ask before installing a game patch");
            PatchPathLoc = Loc.Localize("PatchPath", "Patch Download Directory");
            PatchSpeedLimitLoc = Loc.Localize("PatchSpeedLimit", "Download Speed Limit");
            KeepPatchesLoc = Loc.Localize("KeepPatches", "Keep downloaded patches for future reinstalls");
            ChoosePatchAcquisitionMethodLoc = !IsAriaAvailable
                ? Loc.Localize("PatchAcquisitionMethodNoAria", "Use .NET(HTTP). ARIA(HTTP) requires aria2c on PATH.")
                : Loc.Localize("PatchAcquisitionMethod", "Choose the method used to acquire patches. We recommend \"ARIA(HTTP)\".");

            SettingsAboutLoc = Loc.Localize("SettingsAbout", "About");
            CreditsLoc = Loc.Localize("Credits",
                "Made by goat. Special thanks to Mino, sky, LeonBlade, Wintermute, Zyian,\r\nRoy, Meli, Aida Enna, Aireil, kizer and the angry paissa artist!\r\n\r\nAny issues or requests? Join the Discord or create an issue on GitHub!");
            LicenseLoc = Loc.Localize("License", "Licensed under GPLv3 or later. Click here for more.");
            JoinDiscordLoc = Loc.Localize("JoinDiscord", "Join Discord");
            OpenFaqLoc = Loc.Localize("OpenFaq", "Open FAQ");
            StartBackupToolLoc = Loc.Localize("StartBackupTool", "Start Backup Tool");
            StartOriginalLauncherLoc = Loc.Localize("StartOriginalLauncher", "Start Original Launcher");
            IsFreeTrialLoc = Loc.Localize("IsFreeTrial", "Using free trial account");

            OpenAdvancedSettingsLoc = Loc.Localize("OpenAdvancedSettings", "Open Advanced Settings");
            OpenAdvancedSettingsTipLoc = Loc.Localize("OpenAdvancedSettingsTip", "Opens some settings for advanced users. Please only use these if you know what you're doing.");

            PluginDisabledTagLoc = Loc.Localize("DisabledPlugin", " (disabled)");
        }

        public string OpenPluginsFolderLoc { get; private set; }
        public string SaveSettingsLoc { get; private set; }

        public string SettingsGameLoc { get; private set; }
        public string GamePathLoc { get; private set; }
        public string GamePathSafeguardLoc { get; private set; }
        public string GamePathSafeguardRegionLoc { get; private set; }
        public string SteamCheckBoxLoc { get; private set; }
        public string OtpServerCheckBoxLoc { get; private set; }
        public string OtpServerTooltipLoc { get; private set; }
        public string LearnMoreLoc { get; private set; }
        public string OtpLearnMoreTooltipLoc { get; private set; }
        public string AdditionalArgumentsLoc { get; private set; }
        public string ChooseDpiAwarenessLoc { get; private set; }
        public string ChooseDpiAwarenessHintLoc { get; private set; }
        public string DpiAwarenessAwareLoc { get; private set; }
        public string DpiAwarenessUnawareLoc { get; private set; }
        public string RunIntegrityCheckLoc { get; private set; }
        public string RunIntegrityCheckTooltipLoc { get; private set; }
        public string AutoStartSteamLoc { get; private set; }
        public string AutoStartSteamTooltipLoc { get; private set; }

        public string SettingsGameSettingsLoc { get; private set; }
        public string DirectXLoc { get; private set; }
        public string DirectX9NoticeLoc { get; private set; }
        public string ChooseLanguageLoc { get; private set; }
        public string ChooseLauncherLanguageLoc { get; private set; }
        public string LauncherLanguageHelpCtaLoc { get; private set; }
        public string LauncherLanguageNoticeLoc { get; private set; }

        public string SettingsAutoLaunchLoc { get; private set; }
        public string AutoLaunchHintLoc { get; private set; }
        public string RemoveLoc { get; private set; }
        public string AddNewLoc { get; private set; }
        public string AutoLaunchAddNewToolTipLoc { get; private set; }

        public string SettingsInGameLoc { get; private set; }
        public string InGameAddonDescriptionLoc { get; private set; }
        public string InGameAddonCommandHintLoc { get; private set; }
        public string InGameAddonEnabledCheckBoxLoc { get; private set; }
        public string InGameAddonUpdateChannelLoc { get; private set; }
        public string InGameAddonUpdateChannelReleaseLoc { get; private set; }
        public string InGameAddonUpdateChannelBetaLoc { get; private set; }
        public string InGameAddonUpdateChannelStagingLoc { get; private set; }
        public string InGameAddonUpdateChannelReleaseDescriptionLoc { get; private set; }
        public string InGameAddonUpdateChannelBetaDescriptionLoc { get; private set; }
        public string InGameAddonUpdateChannelStagingDescriptionLoc { get; private set; }
        public string InGameAddonUpdateChannelStagingKeyLoc { get; private set; }
        public string InGameAddonUpdateChannelStagingKeyDescriptionLoc { get; private set; }
        public string InGameAddonChatSettingsLoc { get; private set; }
        public string InGameAddonDiscordBotTokenLoc { get; private set; }
        public string InGameAddonHowLoc { get; private set; }
        public string InGameAddonAddChatChannelLoc { get; private set; }
        public string InGameAddonSetCfChannelLoc { get; private set; }
        public string InGameAddonSetRouletteChannelLoc { get; private set; }
        public string InGameAddonSetRetainerChannelLoc { get; private set; }
        public string InGameAddonChatDelayLoc { get; private set; }
        public string InGameAddonChatDelayDescriptionLoc { get; private set; }
        public string InGameAddonInjectionDelayLoc { get; private set; }
        public string InGameAddonInjectionDelayDescriptionLoc { get; private set; }
        public string InGameAddonLoadMethodLoc { get; private set; }
        public string InGameAddonLoadMethodEntryPointLoc { get; private set; }
        public string InGameAddonLoadMethodDllInjectLoc { get; private set; }
        public string InGameAddonLoadMethodEntryPointDescriptionLoc { get; private set; }
        public string InGameAddonLoadMethodDllInjectDescriptionLoc { get; private set; }
        public string UniversalisHintLoc { get; private set; }
        public string UniversalisOptOutLoc { get; private set; }

        public string PluginsDescriptionLoc { get; private set; }
        public string PluginsToggleLoc { get; private set; }
        public string PluginsDeleteLoc { get; private set; }
        public string PluginsInstallHintLoc { get; private set; }

        public string SettingsPatchingLoc { get; private set; }
        public string AskBeforePatchLoc { get; private set; }
        public string PatchPathLoc { get; private set; }
        public string PatchSpeedLimitLoc { get; private set; }
        public string KeepPatchesLoc { get; private set; }
        public string ChoosePatchAcquisitionMethodLoc { get; private set; }

        public string SettingsAboutLoc { get; private set; }
        public string CreditsLoc { get; private set; }
        public string LicenseLoc { get; private set; }
        public string JoinDiscordLoc { get; private set; }
        public string OpenFaqLoc { get; private set; }
        public string StartBackupToolLoc { get; private set; }
        public string StartOriginalLauncherLoc { get; private set; }
        public string IsFreeTrialLoc { get; private set; }
        public string OpenAdvancedSettingsLoc { get; private set; }
        public string OpenAdvancedSettingsTipLoc { get; private set; }

        public string PluginDisabledTagLoc { get; private set; }
    }
}
