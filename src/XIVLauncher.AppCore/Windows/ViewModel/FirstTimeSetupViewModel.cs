using System;
using System.Collections.Generic;
using System.IO;
using CheapLoc;
using CommunityToolkit.Mvvm.Input;
using XIVLauncher.Common;
using XIVLauncher.Common.Addon;
using XIVLauncher.Common.Util;
using XIVLauncher.Services;
using XIVLauncher.Settings;

namespace XIVLauncher.Windows.ViewModel
{
    public class FirstTimeSetupViewModel : ViewModelBase
    {
        private readonly ILauncherSettingsV3 _settingsOverride;
        private readonly IDialogService _dialogServiceOverride;
        private readonly IShortcutService _shortcutServiceOverride;

        private bool _initialized;
        private int _selectedTabIndex;
        private string _gamePath = string.Empty;
        private int _selectedLanguageIndex = 4;
        private bool _enableHooks = true;
        private bool _wasCompleted;

        public event EventHandler RequestClose;

        public FirstTimeSetupViewModel(
            ILauncherSettingsV3 settings = null,
            IDialogService dialogService = null,
            IShortcutService shortcutService = null)
        {
            _settingsOverride = settings;
            _dialogServiceOverride = dialogService;
            _shortcutServiceOverride = shortcutService;

            SetupLoc();

            var detectedPath = AppUtil.TryGamePaths();
            if (detectedPath != null)
                _gamePath = detectedPath;

            NextCommand = new RelayCommand(Next);
            OnLoadedCommand = new RelayCommand(Initialize);
        }

        private ILauncherSettingsV3 Settings => _settingsOverride ?? LauncherAppState.Settings;
        private IDialogService DialogService => _dialogServiceOverride ?? AppServices.Dialog;
        private IShortcutService ShortcutService => _shortcutServiceOverride ?? AppServices.Shortcut;

        public IRelayCommand NextCommand { get; }
        public IRelayCommand OnLoadedCommand { get; }

        public int SelectedTabIndex
        {
            get => _selectedTabIndex;
            set => SetProperty(ref _selectedTabIndex, value);
        }

        public string GamePath
        {
            get => _gamePath;
            set => SetProperty(ref _gamePath, value);
        }

        public int SelectedLanguageIndex
        {
            get => _selectedLanguageIndex;
            set => SetProperty(ref _selectedLanguageIndex, value);
        }

        public bool EnableHooks
        {
            get => _enableHooks;
            set => SetProperty(ref _enableHooks, value);
        }

        public bool WasCompleted
        {
            get => _wasCompleted;
            private set => SetProperty(ref _wasCompleted, value);
        }

        public void Initialize()
        {
            if (_initialized)
                return;

            _initialized = true;

#if !XL_NOAUTOUPDATE
            if (EnvironmentSettings.IsDisableUpdates || AppUtil.GetBuildOrigin() != "ottercorp/FFXIVQuickLauncher")
            {
#endif
                DialogService.Show(
                    $"你正在使用一个不受支持的XLLauncher版本！\n\n有可能不安全或对账号带来危害。 请从 {LauncherAppState.REPO_URL}/releases 下载干净的版本并重新安装或联系我们。",
                    "XIVLauncherCN",
                    DialogButtons.OK,
                    DialogIcon.Warning);
#if !XL_NOAUTOUPDATE
            }
#endif

            try
            {
                var parentDir = new DirectoryInfo(Environment.CurrentDirectory).Parent;
                var targetPath = parentDir != null
                    ? Path.Combine(parentDir.FullName, "XIVLauncherCN.exe")
                    : Path.Combine(Environment.CurrentDirectory, "XIVLauncherCN.exe");
                ShortcutService.CreateDesktopShortcut("XIVLauncherCN", targetPath);
            }
            catch
            {
                DialogService.Show(
                    "创建快捷方式失败，如需要请手动创建快捷方式到桌面。",
                    "XIVLauncherCN",
                    DialogButtons.OK,
                    DialogIcon.Warning);
            }
        }

        private void Next()
        {
            if (SelectedTabIndex == 0)
            {
                if (string.IsNullOrEmpty(GamePath))
                {
                    DialogService.Show(
                        Loc.Localize("GamePathEmptyError", "Please select a game path."),
                        "Error",
                        DialogButtons.OK,
                        DialogIcon.Error,
                        showHelpLinks: false,
                        showDiscordLink: false);
                    return;
                }

                if (!GameHelpers.LetChoosePath(GamePath))
                {
                    DialogService.Show(
                        Loc.Localize("GamePathSafeguardError", "Please do not select the \"game\" or \"boot\" folder of your game installation, and choose the folder that contains these instead."),
                        "Error",
                        DialogButtons.OK,
                        DialogIcon.Error);
                    return;
                }

                if (!GameHelpers.IsValidGamePath(GamePath))
                {
                    if (DialogService.Show(
                            Loc.Localize("GamePathInvalidConfirm", "The folder you selected has no installation of the game.\nXIVLauncher will install the game the first time you log in.\nContinue?"),
                            "XIVLauncherCN",
                            DialogButtons.YesNo,
                            DialogIcon.Information) != DialogResult.Yes)
                    {
                        return;
                    }
                }

                if (GamePath.StartsWith("C"))
                {
                    if (DialogService.Show(
                            "你选择的游戏路径位于C盘。\nXIVLauncher将会无法正常登陆，请将游戏移出C盘或者使用管理员启动XIVLauncher。",
                            "XIVLauncherCN",
                            DialogButtons.YesNo,
                            DialogIcon.Warning) != DialogResult.Yes)
                    {
                        return;
                    }
                }
            }

            if (SelectedTabIndex == 2)
            {
                Settings.GamePath = new DirectoryInfo(GamePath);
                Settings.Language = (ClientLanguage)SelectedLanguageIndex;
                Settings.InGameAddonEnabled = EnableHooks;

                Settings.AddonList = new List<AddonEntry>();

                WasCompleted = true;
                RequestClose?.Invoke(this, EventArgs.Empty);
                return;
            }

            SelectedTabIndex++;
        }

        public void SetupLoc()
        {
            FirstTimeGamePathLoc = Loc.Localize("ChooseGamePathFTS",
                "Please select the folder your game is installed in.\r\nIt should contain the folders \"game\" and \"boot\".\n\nIf you don't have the game installed, you can choose an empty folder and XIVLauncher will install it for you.");
            FirstTimeSteamNoticeLoc = Loc.Localize("FirstTimeSteamNotice",
                "Please check this box if you are usually launching the game using Steam, or if you have an account with a Steam license.");
            FirstTimeSteamCheckBoxLoc = Loc.Localize("FirstTimeSteamCheckBox", "Enable Steam integration");
            FirstTimeLanguageLoc = Loc.Localize("ChooseLanguageFTS", "Please select which language you want to load the game with.");
            NextLoc = Loc.Localize("Next", "Next");
            FirstTimeDalamudLoc = Loc.Localize("FirstTimeDalamudNotice",
                "Do you want to enable Dalamud?\r\nThis will add some extra functionality to your game, such as RMT chat filtering and Discord notifications for chat messages or Duty Finder pops.\r\n\r\nTo configure these settings, please use the XIVLauncher settings menu and switch to the \"Dalamud\" tab.\r\nEnabling this, however, could cause a false positive in your antivirus software, please check its settings and add any needed exclusions if you run into problems.");
            FirstTimeDalamudCheckBoxLoc = Loc.Localize("FirstTimeDalamudCheckBox", "Enable Dalamud");
        }

        public string FirstTimeGamePathLoc { get; private set; }
        public string FirstTimeSteamNoticeLoc { get; private set; }
        public string FirstTimeSteamCheckBoxLoc { get; private set; }
        public string FirstTimeLanguageLoc { get; private set; }
        public string NextLoc { get; private set; }
        public string FirstTimeDalamudLoc { get; private set; }
        public string FirstTimeDalamudCheckBoxLoc { get; private set; }
    }
}
