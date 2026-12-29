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
using XIVLauncher.Common.PlatformAbstractions;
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
        private int _macRetinaIndex;
        public int MacRetinaIndex
        {
            get => _macRetinaIndex;
            set => SetProperty(ref _macRetinaIndex, value);
        }

        private bool _macMetalHud;
        public bool MacMetalHud
        {
            get => _macMetalHud;
            set => SetProperty(ref _macMetalHud, value);
        }

        private bool _macMSync;
        public bool MacMSync
        {
            get => _macMSync;
            set => SetProperty(ref _macMSync, value);
        }

        private string _unixWineDebug;
        public string UnixWineDebug
        {
            get => _unixWineDebug;
            set => SetProperty(ref _unixWineDebug, value);
        }

        private string _unixEnvironment;
        public string UnixEnvironment
        {
            get => _unixEnvironment;
            set => SetProperty(ref _unixEnvironment, value);
        }

        private string _compatibilityToolPath;
        public bool IsWindows => OperatingSystem.IsWindows();
        public bool IsMacOS => OperatingSystem.IsMacOS();
        public bool HasGameRuntime => AppServices.Platform.GameRuntime != null;
        public string RuntimePathHint => AppServices.Platform.GameRuntime?.PathHint;
        public string CompatibilityToolPath
        {
            get => _compatibilityToolPath;
            set => SetProperty(ref _compatibilityToolPath, value);
        }

        private static readonly double[] MacMetalFxUpscaleFactors = { 2.0, 1.5, 1.33, 1.25 };
        private static readonly int[] MacDxmtMaxFrameRates = { 0, 30, 60, 90, 120 };

        private bool _macMetalFxSpatialEnabled;
        private int _selectedMacMetalFxUpscaleFactorIndex;
        private int _selectedMacDxmtMaxFrameRateIndex;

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
        private readonly List<string> _modernCustomWallpaperPaths = new();
        private readonly List<string> _modernSelectedWallpapers = [ModernWallpapers.BuildBuiltInKey(ModernWallpapers.DefaultBuiltInIndex)];
        private string _previewModernWallpaperKey = ModernWallpapers.BuildBuiltInKey(ModernWallpapers.DefaultBuiltInIndex);
        private bool _isModernNoticeListExpanded;
        private int _selectedModernNoticePositionIndex = (int)ModernNoticePosition.TopLeft;
        private FontOption _selectedEnglishFontOption;
        private FontOption _selectedChineseFontOption;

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
            UnixToolCommand = new AsyncRelayCommand<string>(RunUnixToolAsync);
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
        public IAsyncRelayCommand<string> UnixToolCommand { get; }
        public IAsyncRelayCommand ShowChangelogCommand { get; }
        public IAsyncRelayCommand LogoClickCommand { get; }

        public ObservableCollection<AddonEntry> AddonList { get; } = new();
        public ObservableCollection<FontOption> EnglishFontOptions { get; } = new();
        public ObservableCollection<FontOption> ChineseFontOptions { get; } = new();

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

        public bool MacMetalFxSpatialEnabled
        {
            get => _macMetalFxSpatialEnabled;
            set => SetProperty(ref _macMetalFxSpatialEnabled, value);
        }

        public int SelectedMacMetalFxUpscaleFactorIndex
        {
            get => _selectedMacMetalFxUpscaleFactorIndex;
            set => SetProperty(ref _selectedMacMetalFxUpscaleFactorIndex, value);
        }

        public int SelectedMacDxmtMaxFrameRateIndex
        {
            get => _selectedMacDxmtMaxFrameRateIndex;
            set => SetProperty(ref _selectedMacDxmtMaxFrameRateIndex, value);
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

        public IReadOnlyList<string> ModernCustomWallpaperPaths => _modernCustomWallpaperPaths;

        public IReadOnlyList<string> ModernSelectedWallpapers => _modernSelectedWallpapers;

        public string PreviewModernWallpaperKey
        {
            get => _previewModernWallpaperKey;
            set
            {
                if (string.IsNullOrWhiteSpace(value))
                    return;

                SetProperty(ref _previewModernWallpaperKey, value.Trim());
            }
        }

        public int SelectedModernWallpaperCount => _modernSelectedWallpapers.Count;

        public bool HasMultipleSelectedWallpapers => _modernSelectedWallpapers.Count > 1;

        public int CustomWallpaperCount => _modernCustomWallpaperPaths.Count;

        public bool CanAddCustomWallpaper => _modernCustomWallpaperPaths.Count < ModernWallpapers.MaxCustomWallpapers;

        public int RemainingCustomWallpaperSlots => Math.Max(0, ModernWallpapers.MaxCustomWallpapers - _modernCustomWallpaperPaths.Count);

        public bool IsModernWallpaperSelected(string wallpaperKey) =>
            !string.IsNullOrWhiteSpace(wallpaperKey)
            && _modernSelectedWallpapers.Contains(wallpaperKey, ModernWallpapers.KeyComparer);

        /// <summary>
        /// 切换指定壁纸的选中状态（多选模式，至少保留 1 张壁纸处于选中状态）。
        /// </summary>
        public void ToggleModernWallpaperSelection(string wallpaperKey)
        {
            if (!TryNormalizeValidWallpaperKey(wallpaperKey, out var canonicalKey))
                return;

            var existingIndex = _modernSelectedWallpapers.FindIndex(k => ModernWallpapers.KeyComparer.Equals(k, canonicalKey));
            if (existingIndex >= 0)
            {
                // 至少保留 1 张背景壁纸，防止全部取消后无壁纸可显示
                if (_modernSelectedWallpapers.Count <= 1)
                {
                    PreviewModernWallpaperKey = canonicalKey;
                    return;
                }

                _modernSelectedWallpapers.RemoveAt(existingIndex);
                if (ModernWallpapers.KeyComparer.Equals(_previewModernWallpaperKey, canonicalKey))
                    _previewModernWallpaperKey = _modernSelectedWallpapers[^1];
            }
            else
            {
                _modernSelectedWallpapers.Add(canonicalKey);
                _previewModernWallpaperKey = canonicalKey;
            }

            NotifyModernWallpaperStateChanged();
        }

        /// <summary>
        /// 取消多余多选，仅保留当前预览中的壁纸。
        /// </summary>
        public void KeepOnlyPreviewedModernWallpaper()
        {
            if (_modernSelectedWallpapers.Count <= 1)
                return;

            var keepKey = IsModernWallpaperSelected(_previewModernWallpaperKey)
                ? _previewModernWallpaperKey
                : _modernSelectedWallpapers[0];

            _modernSelectedWallpapers.Clear();
            _modernSelectedWallpapers.Add(keepKey);
            _previewModernWallpaperKey = keepKey;
            NotifyModernWallpaperStateChanged();
        }

        /// <summary>
        /// 批量添加自定义壁纸（上限 4 张），新增项自动加入选中集合并切为当前预览。
        /// </summary>
        public int AddCustomWallpapers(IEnumerable<string> paths, out int skippedDuplicates, out int skippedOverLimit)
        {
            skippedDuplicates = 0;
            skippedOverLimit = 0;
            var added = 0;

            if (paths == null)
                return 0;

            foreach (var rawPath in paths)
            {
                var normalized = ModernWallpapers.NormalizePath(rawPath);
                if (string.IsNullOrEmpty(normalized))
                    continue;

                if (_modernCustomWallpaperPaths.Contains(normalized, ModernWallpapers.PathComparer))
                {
                    skippedDuplicates++;
                    continue;
                }

                if (_modernCustomWallpaperPaths.Count >= ModernWallpapers.MaxCustomWallpapers)
                {
                    skippedOverLimit++;
                    continue;
                }

                _modernCustomWallpaperPaths.Add(normalized);
                var key = ModernWallpapers.BuildCustomKey(normalized);
                if (!_modernSelectedWallpapers.Contains(key, ModernWallpapers.KeyComparer))
                    _modernSelectedWallpapers.Add(key);

                _previewModernWallpaperKey = key;
                added++;
            }

            if (added > 0)
                NotifyModernWallpaperStateChanged();

            return added;
        }

        /// <summary>
        /// 移除一张已添加的自定义壁纸；若它是唯一选中项，则自动回退到默认内置壁纸。
        /// </summary>
        public bool RemoveCustomWallpaper(string customPath)
        {
            var normalized = ModernWallpapers.NormalizePath(customPath);
            if (string.IsNullOrEmpty(normalized))
                return false;

            var idx = _modernCustomWallpaperPaths.FindIndex(p => ModernWallpapers.PathComparer.Equals(p, normalized));
            if (idx < 0)
                return false;

            var removedPath = _modernCustomWallpaperPaths[idx];
            var removedKey = ModernWallpapers.BuildCustomKey(removedPath);
            _modernCustomWallpaperPaths.RemoveAt(idx);
            _modernSelectedWallpapers.RemoveAll(k => ModernWallpapers.KeyComparer.Equals(k, removedKey));

            if (_modernSelectedWallpapers.Count == 0)
                _modernSelectedWallpapers.Add(ModernWallpapers.BuildBuiltInKey(ModernWallpapers.DefaultBuiltInIndex));

            if (ModernWallpapers.KeyComparer.Equals(_previewModernWallpaperKey, removedKey))
                _previewModernWallpaperKey = _modernSelectedWallpapers[^1];

            NotifyModernWallpaperStateChanged();
            return true;
        }

        private bool TryNormalizeValidWallpaperKey(string wallpaperKey, out string canonicalKey)
        {
            canonicalKey = string.Empty;
            if (ModernWallpapers.TryParseBuiltInKey(wallpaperKey, out var builtInIndex))
            {
                canonicalKey = ModernWallpapers.BuildBuiltInKey(builtInIndex);
                return true;
            }

            if (ModernWallpapers.TryParseCustomKey(wallpaperKey, out var customPath))
            {
                var matched = _modernCustomWallpaperPaths.FirstOrDefault(p => ModernWallpapers.PathComparer.Equals(p, customPath));
                if (!string.IsNullOrEmpty(matched))
                {
                    canonicalKey = ModernWallpapers.BuildCustomKey(matched);
                    return true;
                }
            }

            return false;
        }

        private void NotifyModernWallpaperStateChanged()
        {
            OnPropertyChanged(nameof(ModernCustomWallpaperPaths));
            OnPropertyChanged(nameof(ModernSelectedWallpapers));
            OnPropertyChanged(nameof(PreviewModernWallpaperKey));
            OnPropertyChanged(nameof(SelectedModernWallpaperCount));
            OnPropertyChanged(nameof(HasMultipleSelectedWallpapers));
            OnPropertyChanged(nameof(CustomWallpaperCount));
            OnPropertyChanged(nameof(CanAddCustomWallpaper));
            OnPropertyChanged(nameof(RemainingCustomWallpaperSlots));
        }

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

        public FontOption SelectedEnglishFontOption
        {
            get => _selectedEnglishFontOption;
            set => SetProperty(ref _selectedEnglishFontOption, value ?? EnglishFontOptions.FirstOrDefault());
        }

        public FontOption SelectedChineseFontOption
        {
            get => _selectedChineseFontOption;
            set => SetProperty(ref _selectedChineseFontOption, value ?? ChineseFontOptions.FirstOrDefault());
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
                MacMetalFxSpatialEnabled = settings.MacMetalFxSpatialEnabled == true;
                SelectedMacMetalFxUpscaleFactorIndex = ResolveMacMetalFxUpscaleFactorIndex(settings.MacMetalFxSpatialUpscaleFactor);
                SelectedMacDxmtMaxFrameRateIndex = ResolveMacDxmtMaxFrameRateIndex(settings.MacDxmtMaxFrameRate);
                UnixEnvironment = settings.UnixEnvironment ?? string.Empty;
                UnixWineDebug = settings.UnixWineDebug ?? string.Empty;
                MacMSync = settings.MacMSync ?? true;
                MacMetalHud = settings.MacMetalHud ?? false;
                MacRetinaIndex = settings.MacRetinaMode switch { true => 1, false => 2, _ => 0 };

                VersionText = $"XIVLauncher - v{AppUtil.GetAssemblyVersion()} - {AppUtil.GetGitHash()} - {Environment.Version}";

                SpeedLimit = (decimal)settings.SpeedLimitBytes / BytesToMb;
                IsFreeTrial = settings.IsFt == true;
                SelectedCredTypeIndex = (int)AppServices.Platform.GetCredentialType(settings.CredType);
                SelectedUiStyleIndex = (int)settings.UiStyle.GetValueOrDefault(LauncherUiStyle.Classic);
                SelectedModernThemeModeIndex = (int)settings.ModernThemeMode.GetValueOrDefault(ModernThemeMode.Dark);
                SelectedModernAccentColor = NormalizeModernAccentColor(settings.ModernAccentColor);
                var loadedCustomWallpapers = ModernWallpapers.ResolveCustomWallpapers(settings, requireExistingFiles: true);
                var loadedSelectedWallpapers = ModernWallpapers.ResolveSelectedWallpapers(settings, loadedCustomWallpapers);
                _modernCustomWallpaperPaths.Clear();
                _modernCustomWallpaperPaths.AddRange(loadedCustomWallpapers);
                _modernSelectedWallpapers.Clear();
                _modernSelectedWallpapers.AddRange(loadedSelectedWallpapers);
                _previewModernWallpaperKey = _modernSelectedWallpapers[0];
                NotifyModernWallpaperStateChanged();
                IsModernNoticeListExpanded = settings.ModernNoticeListExpanded == true;
                SelectedModernNoticePositionIndex = (int)NormalizeModernNoticePosition(settings.ModernNoticePosition);

                var installedFonts = AppServices.Fonts.GetInstalledFontFamilies();
                SelectedEnglishFontOption = PopulateFontOptions(EnglishFontOptions, installedFonts, settings.CustomEnglishFont);
                SelectedChineseFontOption = PopulateFontOptions(ChineseFontOptions, installedFonts, settings.CustomChineseFont);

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
            public bool MacMetalFxSpatialEnabled { get; init; }
            public double MacMetalFxSpatialUpscaleFactor { get; init; }
            public int MacDxmtMaxFrameRate { get; init; }
            public string UnixEnvironment { get; init; }
            public string UnixWineDebug { get; init; }
            public bool MacMSync { get; init; }
            public bool MacMetalHud { get; init; }
            public int MacRetinaIndex { get; init; }
            public long SpeedLimitBytes { get; init; }
            public bool IsFreeTrial { get; init; }
            public int SelectedCredTypeIndex { get; init; }
            public LauncherUiStyle UiStyle { get; init; }
            public ModernThemeMode ModernThemeMode { get; init; }
            public string ModernAccentColor { get; init; }
            public string ModernCustomWallpaperPathsKey { get; init; }
            public string ModernSelectedWallpapersKey { get; init; }
            public bool ModernNoticeListExpanded { get; init; }
            public ModernNoticePosition ModernNoticePosition { get; init; }
            public string CustomEnglishFont { get; init; }
            public string CustomChineseFont { get; init; }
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
            MacMetalFxSpatialEnabled = IsMacOS && MacMetalFxSpatialEnabled,
            MacMetalFxSpatialUpscaleFactor = IsMacOS ? GetSelectedMacMetalFxUpscaleFactor() : MacMetalFxUpscaleFactors[0],
            MacDxmtMaxFrameRate = IsMacOS ? GetSelectedMacDxmtMaxFrameRate() : 0,
            UnixEnvironment = UnixEnvironment,
            UnixWineDebug = UnixWineDebug?.Trim() ?? string.Empty,
            MacMSync = MacMSync,
            MacMetalHud = MacMetalHud,
            MacRetinaIndex = MacRetinaIndex,
            SpeedLimitBytes = (long)((SpeedLimit ?? 0m) * BytesToMb),
            IsFreeTrial = IsFreeTrial,
            SelectedCredTypeIndex = IsWindows ? SelectedCredTypeIndex : 0,
            UiStyle = SelectedUiStyleIndex == (int)LauncherUiStyle.Modern ? LauncherUiStyle.Modern : LauncherUiStyle.Classic,
            ModernThemeMode = SelectedModernThemeModeIndex == (int)ModernThemeMode.Light ? ModernThemeMode.Light : ModernThemeMode.Dark,
            ModernAccentColor = NormalizeModernAccentColor(SelectedModernAccentColor),
            ModernCustomWallpaperPathsKey = string.Join("\n", _modernCustomWallpaperPaths),
            ModernSelectedWallpapersKey = string.Join("\n", _modernSelectedWallpapers.OrderBy(static k => k, ModernWallpapers.KeyComparer)),
            ModernNoticeListExpanded = IsModernNoticeListExpanded,
            ModernNoticePosition = NormalizeModernNoticePosition((ModernNoticePosition)SelectedModernNoticePositionIndex),
            CustomEnglishFont = SelectedEnglishFontOption?.Value ?? string.Empty,
            CustomChineseFont = SelectedChineseFontOption?.Value ?? string.Empty,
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

            if (HasGameRuntime && !UnixLaunchEnvironment.TryParse(
                    UnixWineDebug, UnixEnvironment, out _, out var invalidLine))
            {
                DialogService.Show(string.Format(UnixInvalidLoc, invalidLine), "XIVLauncherCN", DialogButtons.OK, DialogIcon.Error);
                return;
            }

            LastSaveChangedHeadlinesSource = false;
            var settings = Settings;
            if (settings != null)
            {
                // 在修改任何持久化设置（尤其是 CredType）之前先校验并复制所有自定义壁纸，
                // 避免壁纸失败提前返回导致配置部分写入或跳过凭据迁移。
                if (!TryPersistCustomWallpapers(
                    _modernCustomWallpaperPaths,
                    out var persistedCustomPaths,
                    out var pathRemap,
                    out var newlyCreatedFiles,
                    out var copyError))
                {
                    CleanupFilesBestEffort(newlyCreatedFiles);
                    DialogService.Show(
                        $"保存自定义壁纸失败：{copyError}",
                        "XIVLauncher Error",
                        DialogButtons.OK,
                        DialogIcon.Error);
                    return;
                }

                var persistedSelectedKeys = RemapSelectedWallpaperKeys(_modernSelectedWallpapers, pathRemap, persistedCustomPaths);
                var persistedPreviewKey = RemapSingleWallpaperKey(_previewModernWallpaperKey, pathRemap, persistedSelectedKeys);

                var fallbackBuiltInIndex = ModernWallpapers.DefaultBuiltInIndex;
                foreach (var key in persistedSelectedKeys)
                {
                    if (ModernWallpapers.TryParseBuiltInKey(key, out var builtInIndex))
                    {
                        fallbackBuiltInIndex = builtInIndex;
                        break;
                    }
                }

                string legacySingleCustomPath = null;
                if (persistedSelectedKeys.Count == 1
                    && ModernWallpapers.TryParseCustomKey(persistedSelectedKeys[0], out var singleCustomPath))
                {
                    legacySingleCustomPath = singleCustomPath;
                }

                var previousClientLang = settings.Language;
                var previousLauncherLang = settings.LauncherLanguage;

                // 使用批量更新作用域，把 20+ 项设置变更合并为单次磁盘写入
                using (settings.BeginBatchUpdate())
                {
                    if (HasGameRuntime)
                    {
                        settings.CompatibilityToolPath = CompatibilityToolPath?.Trim() ?? string.Empty;
                        settings.UnixWineDebug = UnixWineDebug?.Trim() ?? string.Empty;
                        settings.UnixEnvironment = UnixEnvironment ?? string.Empty;
                    }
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
                    if (IsMacOS)
                    {
                        settings.MacMetalFxSpatialEnabled = MacMetalFxSpatialEnabled;
                        settings.MacMetalFxSpatialUpscaleFactor = GetSelectedMacMetalFxUpscaleFactor();
                        settings.MacDxmtMaxFrameRate = GetSelectedMacDxmtMaxFrameRate();
                        settings.MacMSync = MacMSync;
                        settings.MacMetalHud = MacMetalHud;
                        settings.MacRetinaMode = MacRetinaIndex switch { 1 => true, 2 => false, _ => null };
                    }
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
                    settings.ModernWallpaperIndex = fallbackBuiltInIndex;
                    settings.ModernCustomWallpaperPath = legacySingleCustomPath;
                    settings.ModernCustomWallpaperPaths = persistedCustomPaths;
                    settings.ModernSelectedWallpapers = persistedSelectedKeys;
                    settings.ModernNoticeListExpanded = IsModernNoticeListExpanded;
                    settings.ModernNoticePosition = NormalizeModernNoticePosition((ModernNoticePosition)SelectedModernNoticePositionIndex);
                    settings.CustomEnglishFont = LauncherFonts.NormalizeFontName(SelectedEnglishFontOption?.Value);
                    settings.CustomChineseFont = LauncherFonts.NormalizeFontName(SelectedChineseFontOption?.Value);
                }

                AppServices.Fonts.ApplyFonts(settings.CustomEnglishFont, settings.CustomChineseFont);

                _modernCustomWallpaperPaths.Clear();
                _modernCustomWallpaperPaths.AddRange(persistedCustomPaths);
                _modernSelectedWallpapers.Clear();
                _modernSelectedWallpapers.AddRange(persistedSelectedKeys);
                _previewModernWallpaperKey = persistedPreviewKey;
                NotifyModernWallpaperStateChanged();
                CleanupOrphanedCustomWallpapers(persistedCustomPaths);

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

        private static ModernNoticePosition NormalizeModernNoticePosition(ModernNoticePosition? position)
        {
            var value = position.GetValueOrDefault(ModernNoticePosition.TopLeft);
            return Enum.IsDefined(typeof(ModernNoticePosition), value) ? value : ModernNoticePosition.TopLeft;
        }

        private static FontOption PopulateFontOptions(
            ObservableCollection<FontOption> target,
            IReadOnlyList<string> installedFonts,
            string configuredFont)
        {
            target.Clear();

            var defaultOption = new FontOption(null, FontOption.DefaultDisplayName);
            target.Add(defaultOption);

            var normalizedConfigured = LauncherFonts.NormalizeFontName(configuredFont);
            FontOption matchedOption = null;

            foreach (var fontName in installedFonts)
            {
                var option = new FontOption(fontName, fontName);
                target.Add(option);

                if (matchedOption == null
                    && normalizedConfigured != null
                    && string.Equals(fontName, normalizedConfigured, StringComparison.OrdinalIgnoreCase))
                {
                    matchedOption = option;
                }
            }

            if (normalizedConfigured == null)
                return defaultOption;

            if (matchedOption != null)
                return matchedOption;

            // 兼容本地化字体别名（例如配置文件写入了英文名但系统列表展示了中文名）
            if (AppServices.Fonts.IsFontAvailable(normalizedConfigured))
            {
                var aliasOption = new FontOption(normalizedConfigured, normalizedConfigured);
                target.Insert(1, aliasOption);
                return aliasOption;
            }

            // 配置中记录的字体未在系统中找到资源：保留条目并明确标注已回退默认，避免打开设置即误触发未保存状态
            var missingOption = new FontOption(normalizedConfigured, $"{normalizedConfigured}（未找到，使用默认）", isMissing: true);
            target.Insert(1, missingOption);
            return missingOption;
        }

        private double GetSelectedMacMetalFxUpscaleFactor()
            => _selectedMacMetalFxUpscaleFactorIndex >= 0 && _selectedMacMetalFxUpscaleFactorIndex < MacMetalFxUpscaleFactors.Length
                ? MacMetalFxUpscaleFactors[_selectedMacMetalFxUpscaleFactorIndex]
                : MacMetalFxUpscaleFactors[0];

        private int GetSelectedMacDxmtMaxFrameRate()
            => _selectedMacDxmtMaxFrameRateIndex >= 0 && _selectedMacDxmtMaxFrameRateIndex < MacDxmtMaxFrameRates.Length
                ? MacDxmtMaxFrameRates[_selectedMacDxmtMaxFrameRateIndex]
                : MacDxmtMaxFrameRates[0];

        private static int ResolveMacMetalFxUpscaleFactorIndex(double? factor)
        {
            if (!factor.HasValue || !double.IsFinite(factor.Value))
                return 0;

            var bestIndex = 0;
            var bestDiff = double.MaxValue;
            for (var i = 0; i < MacMetalFxUpscaleFactors.Length; i++)
            {
                var diff = Math.Abs(MacMetalFxUpscaleFactors[i] - factor.Value);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    bestIndex = i;
                }
            }

            return bestIndex;
        }

        private static int ResolveMacDxmtMaxFrameRateIndex(int? maxFrameRate)
        {
            var value = maxFrameRate.GetValueOrDefault(0);
            var index = Array.IndexOf(MacDxmtMaxFrameRates, value);
            return index >= 0 ? index : 0;
        }

        private static bool TryPersistCustomWallpapers(
            IReadOnlyList<string> sourcePaths,
            out List<string> persistedPaths,
            out Dictionary<string, string> pathRemap,
            out List<string> newlyCreatedFiles,
            out string errorMessage)
        {
            persistedPaths = new List<string>(sourcePaths.Count);
            pathRemap = new Dictionary<string, string>(ModernWallpapers.PathComparer);
            newlyCreatedFiles = new List<string>();
            errorMessage = null;

            if (sourcePaths.Count == 0)
                return true;

            try
            {
                var wallpaperDir = Path.GetFullPath(Path.Combine(Paths.RoamingPath, "modern_wallpapers"));
                Directory.CreateDirectory(wallpaperDir);

                foreach (var rawSource in sourcePaths)
                {
                    if (persistedPaths.Count >= ModernWallpapers.MaxCustomWallpapers)
                        break;

                    var fullSource = ModernWallpapers.NormalizePath(rawSource);
                    if (string.IsNullOrEmpty(fullSource) || !File.Exists(fullSource))
                    {
                        errorMessage = $"所选图片文件不存在：{rawSource}";
                        return false;
                    }

                    // 已位于托管目录内的自定义壁纸直接复用，避免重复复制导致缓存失效
                    var sourceDir = Path.GetDirectoryName(fullSource);
                    if (!string.IsNullOrEmpty(sourceDir)
                        && ModernWallpapers.PathComparer.Equals(Path.GetFullPath(sourceDir), wallpaperDir))
                    {
                        persistedPaths.Add(fullSource);
                        pathRemap[fullSource] = fullSource;
                        continue;
                    }

                    var extension = Path.GetExtension(fullSource);
                    if (string.IsNullOrWhiteSpace(extension))
                        extension = ".png";

                    var fileName = $"custom_{Guid.NewGuid().ToString("N")[..12]}{extension.ToLowerInvariant()}";
                    var targetPath = Path.GetFullPath(Path.Combine(wallpaperDir, fileName));
                    File.Copy(fullSource, targetPath, overwrite: false);
                    newlyCreatedFiles.Add(targetPath);

                    persistedPaths.Add(targetPath);
                    pathRemap[fullSource] = targetPath;
                }

                return true;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "复制自定义壁纸文件失败");
                errorMessage = ex.Message;
                return false;
            }
        }

        private static List<string> RemapSelectedWallpaperKeys(
            IReadOnlyList<string> selectedKeys,
            IReadOnlyDictionary<string, string> pathRemap,
            IReadOnlyList<string> persistedCustomPaths)
        {
            var validCustomSet = new HashSet<string>(persistedCustomPaths, ModernWallpapers.PathComparer);
            var result = new List<string>(selectedKeys.Count);
            var seen = new HashSet<string>(ModernWallpapers.KeyComparer);

            foreach (var key in selectedKeys)
            {
                if (ModernWallpapers.TryParseBuiltInKey(key, out var builtInIndex))
                {
                    var normalized = ModernWallpapers.BuildBuiltInKey(builtInIndex);
                    if (seen.Add(normalized))
                        result.Add(normalized);
                }
                else if (ModernWallpapers.TryParseCustomKey(key, out var customPath))
                {
                    var mapped = pathRemap.TryGetValue(customPath, out var persisted) ? persisted : customPath;
                    if (validCustomSet.Contains(mapped))
                    {
                        var normalized = ModernWallpapers.BuildCustomKey(mapped);
                        if (seen.Add(normalized))
                            result.Add(normalized);
                    }
                }
            }

            if (result.Count == 0)
                result.Add(ModernWallpapers.BuildBuiltInKey(ModernWallpapers.DefaultBuiltInIndex));

            return result;
        }

        private static string RemapSingleWallpaperKey(
            string key,
            IReadOnlyDictionary<string, string> pathRemap,
            IReadOnlyList<string> fallbackSelectedKeys)
        {
            if (ModernWallpapers.TryParseCustomKey(key, out var customPath)
                && pathRemap.TryGetValue(customPath, out var mapped))
            {
                var remappedKey = ModernWallpapers.BuildCustomKey(mapped);
                if (fallbackSelectedKeys.Contains(remappedKey, ModernWallpapers.KeyComparer))
                    return remappedKey;
            }
            else if (fallbackSelectedKeys.Contains(key, ModernWallpapers.KeyComparer))
            {
                return key;
            }

            return fallbackSelectedKeys[0];
        }

        private static void CleanupFilesBestEffort(IEnumerable<string> paths)
        {
            foreach (var path in paths)
            {
                try
                {
                    if (File.Exists(path))
                        File.Delete(path);
                }
                catch (Exception ex)
                {
                    Log.Debug(ex, "清理临时自定义壁纸文件失败: {FilePath}", path);
                }
            }
        }

        private static void CleanupOrphanedCustomWallpapers(IReadOnlyList<string> activeCustomPaths)
        {
            try
            {
                var wallpaperDir = Path.GetFullPath(Path.Combine(Paths.RoamingPath, "modern_wallpapers"));
                if (!Directory.Exists(wallpaperDir))
                    return;

                var activeSet = new HashSet<string>(activeCustomPaths, ModernWallpapers.PathComparer);
                foreach (var file in Directory.EnumerateFiles(wallpaperDir, "custom_*"))
                {
                    var fullPath = Path.GetFullPath(file);
                    if (activeSet.Contains(fullPath))
                        continue;

                    try
                    {
                        File.Delete(fullPath);
                    }
                    catch (Exception ex)
                    {
                        Log.Debug(ex, "清理未引用的旧自定义壁纸失败: {FilePath}", fullPath);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "扫描自定义壁纸目录以清理孤立文件失败");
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

        private async Task RunUnixToolAsync(string action)
        {
            var runtime = AppServices.Platform.GameRuntime;
            if (runtime is not IUnixRuntimeTools tools)
                return;
            try
            {
                if (action == "Open")
                {
                    if (!Directory.Exists(tools.PrefixPath))
                        throw new DirectoryNotFoundException(tools.PrefixPath);
                    ShellService.OpenFolder(tools.PrefixPath);
                    return;
                }

                if (action is "Reset" or "Clear")
                {
                    var prompt = action == "Reset" ? UnixResetConfirmLoc : UnixClearConfirmLoc;
                    if (await DialogService.ShowAsync(prompt, UnixToolsLoc, DialogButtons.YesNo, DialogIcon.Warning) != DialogResult.Yes)
                        return;
                    if (!await tools.WaitForPrefixIdleAsync(Settings.CompatibilityToolPath?.Trim()))
                    {
                        DialogService.Show(UnixBusyLoc, UnixToolsLoc, DialogButtons.OK, DialogIcon.Warning);
                        return;
                    }
                }
                else if (GameHelpers.CheckIsGameOpen(runtime, Settings.GamePath))
                {
                    DialogService.Show(UnixBusyLoc, UnixToolsLoc, DialogButtons.OK, DialogIcon.Warning);
                    return;
                }

                switch (action)
                {
                    case "Winecfg":
                    case "Regedit":
                        var utility = action == "Winecfg" ? WineUtility.Winecfg : WineUtility.Regedit;
                        await tools.RunUtilityAsync(utility, Settings.CompatibilityToolPath?.Trim(),
                            Settings.GamePath ?? new DirectoryInfo(Paths.RoamingPath));
                        break;
                    case "Reset":
                        var backup = tools.BackupPrefix();
                        DialogService.Show(UnixDoneLoc + Environment.NewLine + backup, UnixToolsLoc);
                        break;
                    case "Clear":
                        await tools.ClearShaderCacheAsync();
                        DialogService.Show(UnixDoneLoc, UnixToolsLoc);
                        break;
                }
            }
            catch (Exception ex)
            {
                DialogService.Show(ex.Message, UnixToolsLoc, DialogButtons.OK, DialogIcon.Error);
            }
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
            MacDxmtSectionTitleLoc = Loc.Localize("MacDxmtSectionTitle", "Graphics Rendering (DXMT)");
            UnixDoneLoc = Loc.Localize("UnixDone", "Completed");
            UnixBusyLoc = Loc.Localize("UnixBusy", "Close the game and Wine tools first.");
            UnixClearConfirmLoc = Loc.Localize("UnixClearConfirm", "Clear FFXIV’s DXMT cache? Shaders will recompile during gameplay.");
            UnixResetConfirmLoc = Loc.Localize("UnixResetConfirm", "Move the prefix to a backup? The next launch will create a new prefix with default settings.");
            UnixClearLoc = Loc.Localize("UnixClear", "Clear DXMT shader cache");
            UnixResetLoc = Loc.Localize("UnixReset", "Back up and reset prefix");
            UnixOpenLoc = Loc.Localize("UnixOpen", "Open prefix");
            UnixToolsLoc = Loc.Localize("UnixTools", "Wine / Proton troubleshooting");
            UnixInvalidLoc = Loc.Localize("UnixInvalid", "Invalid, duplicate or reserved environment variable on line {0}.");
            UnixEnvironmentLoc = Loc.Localize("UnixEnvironment", "Environment variables (one NAME=value per line, stored in plain text)");
            UnixAdvancedLoc = Loc.Localize("UnixAdvanced", "Wine / Proton advanced settings");
            MacMSyncLoc = Loc.Localize("MacMSync", "Enable MSync");
            MacMetalHudLoc = Loc.Localize("MacMetalHud", "Show Metal performance HUD");
            MacRetinaOffLoc = Loc.Localize("MacRetinaOff", "Disable");
            MacRetinaOnLoc = Loc.Localize("MacRetinaOn", "Enable");
            MacRetinaKeepLoc = Loc.Localize("MacRetinaKeep", "Keep current Wine setting");
            MacRetinaLoc = Loc.Localize("MacRetina", "Retina mode");
            MacMetalFxSpatialEnabledLoc = Loc.Localize("MacMetalFxSpatialEnabled", "Enable MetalFX Spatial Upscaling");
            MacMetalFxSpatialEnabledHintLoc = Loc.Localize("MacMetalFxSpatialEnabledHint", "Use Apple MetalFX spatial upscaling for sharper output on Retina displays (requires Apple Silicon; disabled by default).");
            MacMetalFxUpscaleFactorLoc = Loc.Localize("MacMetalFxUpscaleFactor", "Upscale Factor");
            MacMetalFxUpscaleFactorHintLoc = Loc.Localize("MacMetalFxUpscaleFactorHint", "Pair a lower in-game resolution with 2.0x for Retina displays; 1.5x is recommended on 4K displays to manage memory usage.");
            MacMetalFxUpscaleFactorRecommendedLoc = Loc.Localize("MacMetalFxUpscaleFactorRecommended", "2.0× (Recommended)");
            MacDxmtMaxFrameRateLoc = Loc.Localize("MacDxmtMaxFrameRate", "DXMT Frame Rate Limit");
            MacDxmtMaxFrameRateHintLoc = Loc.Localize("MacDxmtMaxFrameRateHint", "Limit the maximum frame rate presented by DXMT, independent of MetalFX; select Unlimited to follow in-game settings.");
            MacDxmtMaxFrameRateUnlimitedLoc = Loc.Localize("MacDxmtMaxFrameRateUnlimited", "Unlimited (Follow Game)");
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
        public string MacDxmtSectionTitleLoc { get; private set; }
        public string UnixDoneLoc { get; private set; }
        public string UnixBusyLoc { get; private set; }
        public string UnixClearConfirmLoc { get; private set; }
        public string UnixResetConfirmLoc { get; private set; }
        public string UnixClearLoc { get; private set; }
        public string UnixResetLoc { get; private set; }
        public string UnixOpenLoc { get; private set; }
        public string UnixToolsLoc { get; private set; }
        public string UnixInvalidLoc { get; private set; }
        public string UnixEnvironmentLoc { get; private set; }
        public string UnixAdvancedLoc { get; private set; }
        public string MacMSyncLoc { get; private set; }
        public string MacMetalHudLoc { get; private set; }
        public string MacRetinaOffLoc { get; private set; }
        public string MacRetinaOnLoc { get; private set; }
        public string MacRetinaKeepLoc { get; private set; }
        public string MacRetinaLoc { get; private set; }
        public string MacMetalFxSpatialEnabledLoc { get; private set; }
        public string MacMetalFxSpatialEnabledHintLoc { get; private set; }
        public string MacMetalFxUpscaleFactorLoc { get; private set; }
        public string MacMetalFxUpscaleFactorHintLoc { get; private set; }
        public string MacMetalFxUpscaleFactorRecommendedLoc { get; private set; }
        public string MacDxmtMaxFrameRateLoc { get; private set; }
        public string MacDxmtMaxFrameRateHintLoc { get; private set; }
        public string MacDxmtMaxFrameRateUnlimitedLoc { get; private set; }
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
