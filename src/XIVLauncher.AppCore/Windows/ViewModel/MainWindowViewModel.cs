using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheapLoc;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using XIVLauncher.Accounts;
using XIVLauncher.Common;
using XIVLauncher.Common.Game;
using XIVLauncher.PlatformAbstractions;
using XIVLauncher.Services;
using XIVLauncher.Settings;
using XIVLauncher.Support;
using XIVLauncher.Xaml;

namespace XIVLauncher.Windows.ViewModel
{
    public enum WorldStatusColorState
    {
        Unknown,
        Online,
        Offline,
        Error,
    }

    public partial class MainWindowViewModel : ViewModelBase
    {
        public const string PresudoPassword = "********假的密码********";
        public const string RechargeCenterUrl = "https://pay.sdo.com/item/GWPAY-100001900";
        public const string ItemShopUrl = "https://qu.sdo.com/tools-shop?merchantId=1";
        public const string RisingStonesUrl = "https://ff14risingstones.web.sdo.com/pc/";

        private readonly ILauncherSettingsV3 _settingsOverride;
        private readonly IDialogService _dialogServiceOverride;
        private readonly IUiDispatcher _dispatcherOverride;
        private readonly IAppLifetime _appLifetimeOverride;
        private readonly IFilePickerService _filePickerServiceOverride;
        private readonly IWindowService _windowServiceOverride;
        private readonly IShellService _shellServiceOverride;

        private ILauncherSettingsV3 _settings => _settingsOverride ?? LauncherAppState.Settings;
        private IDialogService _dialogService => _dialogServiceOverride ?? AppServices.Dialog;
        private IUiDispatcher _dispatcher => _dispatcherOverride ?? AppServices.Dispatcher;
        private IAppLifetime _appLifetime => _appLifetimeOverride ?? AppServices.Lifetime;
        private IFilePickerService _filePickerService => _filePickerServiceOverride ?? AppServices.FilePicker;
        private IWindowService _windowService => _windowServiceOverride ?? AppServices.Windows;
        private IShellService _shellService => _shellServiceOverride ?? AppServices.Shell;

        private readonly object _loginCtsLock = new();
        private CancellationTokenSource _loginCts;

        private readonly object _injectPollLock = new();
        private CancellationTokenSource _injectPollCts;

        // 现代模式分步登录：缓存登录成功后的会话结果、归属账号标识、获取时间与已校验的游戏安装目标
        private readonly object _modernSessionLock = new();
        private long _modernSessionVersion;
        private CancellationTokenSource _modernSessionCts;
        private bool _isWindowClosed;
        private Launcher.LoginResult _modernLoginResult;
        private DateTime _modernLoginObtainedAtUtc;
        private string _modernAccountId;
        private string _modernAccountSndaId;
        private readonly RisingStonesAvatarClient _risingStonesAvatar = new();
        private string _modernCheckedGamePath;
        private string _modernCheckedAreaId;
        private static readonly TimeSpan ModernSessionRefreshThreshold = TimeSpan.FromMinutes(4);

        public Launcher Launcher { get; private set; }

        public AccountManager AccountManager { get; private set; } = LauncherAppState.AccountManager;

        public NewsViewModel News { get; }

        public NewsDetailViewModel NewsDetail { get; }

        public WorldStatusViewModel WorldStatus { get; }

        public ModernActivitiesViewModel Activities { get; }

        public event Action ActivateRequested;
        public event Action HideRequested;
        public event Action ReloadHeadlinesRequested;
        public event Action SettingsReloadRequested;
        public event Action UiAppearanceChanged;

        public ObservableCollection<SdoArea> SdoAreas { get; } = new();
        public ObservableCollection<GuiLoginType> LoginTypes { get; }

        public bool IsDebugBuild =>
#if DEBUG
            true;
#else
            false;
#endif

        public enum AfterLoginAction
        {
            Start,
            StartWithoutDalamud,
            StartWithoutPlugins,
            StartWithoutThird,
            UpdateOnly,
            Repair,
            CancelLogin,
            ForceQR,
            SignInOnly
        }

        public enum LoginCard
        {
            Logining = 0,
            MainPage = 1,
            ScanQrCode = 2,
            InjectMode = 3,
            Captcha = 4
        }

        public MainWindowViewModel(
            ILauncherSettingsV3 settings = null,
            IDialogService dialogService = null,
            IUiDispatcher dispatcher = null,
            IAppLifetime appLifetime = null,
            IFilePickerService filePickerService = null,
            IWindowService windowService = null,
            IShellService shellService = null)
        {
            _settingsOverride = settings;
            _dialogServiceOverride = dialogService;
            _dispatcherOverride = dispatcher;
            _appLifetimeOverride = appLifetime;
            _filePickerServiceOverride = filePickerService;
            _windowServiceOverride = windowService;
            _shellServiceOverride = shellService;

            SetupLoc();

            StartLoginCommand = new AsyncRelayCommand(() => ExecuteLoginCommandAsync(AfterLoginAction.Start), () => !IsLoggingIn);
            LoginNoStartCommand = new AsyncRelayCommand(() => ExecuteLoginCommandAsync(AfterLoginAction.UpdateOnly), () => !IsLoggingIn);
            LoginNoDalamudCommand = new AsyncRelayCommand(() => ExecuteLoginCommandAsync(AfterLoginAction.StartWithoutDalamud), () => !IsLoggingIn);
            LoginNoPluginsCommand = new AsyncRelayCommand(() => ExecuteLoginCommandAsync(AfterLoginAction.StartWithoutPlugins), () => !IsLoggingIn);
            LoginNoThirdCommand = new AsyncRelayCommand(() => ExecuteLoginCommandAsync(AfterLoginAction.StartWithoutThird), () => !IsLoggingIn);
            LoginRepairCommand = new AsyncRelayCommand(() => ExecuteLoginCommandAsync(AfterLoginAction.Repair), () => !IsLoggingIn);
            LoginCancelCommand = new RelayCommand(CancelLogin);
            LoginForceQRCommand = new AsyncRelayCommand(() => ExecuteLoginCommandAsync(AfterLoginAction.ForceQR), () => !IsLoggingIn);
            InjectModeSwitchCommand = new RelayCommand(SwitchMode, () => !IsLoggingIn);
            InjectGameCommand = new AsyncRelayCommand(TryInjectGameAsync, () => !IsInjecting);
            SubmitCaptchaCommand = new RelayCommand(() => _captchaTcs?.TrySetResult(CaptchaCode));
            WorldStatusCommand = new RelayCommand(OpenWorldStatus);
            BackToLoginCommand = new RelayCommand(() => SwitchCard(LoginCard.MainPage));
            BringToFrontCommand = new RelayCommand(BringSelectedProcessToFront);
            CancelQueueCommand = new RelayCommand(() => IsLoadingDialogOpen = false);
            FakeStartCommand = new AsyncRelayCommand(ExecuteFakeStartAsync);
            ToggleModernThemeModeCommand = new RelayCommand(ToggleModernThemeMode);
            RefreshContentCommand = new AsyncRelayCommand(RefreshContentAsync);

            // 现代模式独立命令：阶段一仅登录进入主页，阶段二在主页内启动游戏或切换账号
            ModernSignInCommand = new AsyncRelayCommand(ExecuteModernSignInCommandAsync, () => !IsLoggingIn && !IsLaunchingGame);
            ModernLaunchGameCommand = new AsyncRelayCommand(() => ExecuteModernLaunchCommandAsync(AfterLoginAction.Start), () => !IsLoggingIn && !IsLaunchingGame && IsModernLoggedIn);
            ModernLaunchNoStartCommand = new AsyncRelayCommand(() => ExecuteModernLaunchCommandAsync(AfterLoginAction.UpdateOnly), () => !IsLoggingIn && !IsLaunchingGame && IsModernLoggedIn);
            ModernLaunchNoDalamudCommand = new AsyncRelayCommand(() => ExecuteModernLaunchCommandAsync(AfterLoginAction.StartWithoutDalamud), () => !IsLoggingIn && !IsLaunchingGame && IsModernLoggedIn);
            ModernLaunchNoPluginsCommand = new AsyncRelayCommand(() => ExecuteModernLaunchCommandAsync(AfterLoginAction.StartWithoutPlugins), () => !IsLoggingIn && !IsLaunchingGame && IsModernLoggedIn);
            ModernLaunchNoThirdCommand = new AsyncRelayCommand(() => ExecuteModernLaunchCommandAsync(AfterLoginAction.StartWithoutThird), () => !IsLoggingIn && !IsLaunchingGame && IsModernLoggedIn);
            ModernLaunchRepairCommand = new AsyncRelayCommand(() => ExecuteModernLaunchCommandAsync(AfterLoginAction.Repair), () => !IsLoggingIn && !IsLaunchingGame && IsModernLoggedIn);
            ModernSwitchAccountCommand = new RelayCommand(SwitchModernAccount, () => !IsLoggingIn && !IsLaunchingGame);
            CancelModernAddAccountCommand = new RelayCommand(CancelModernAddAccount, () => !IsLoggingIn && !IsLaunchingGame && IsModernAddingAccount);
            OpenRechargeCenterCommand = new AsyncRelayCommand(() => OpenSdoWebLinkAsync(RechargeCenterUrl, SdoWebUrlHelper.PaymentAppId));
            OpenItemShopCommand = new AsyncRelayCommand(() => OpenSdoWebLinkAsync(ItemShopUrl, SdoWebUrlHelper.ShoppingAppId));
            OpenRisingStonesCommand = new AsyncRelayCommand(() => OpenSdoWebLinkAsync(RisingStonesUrl, SdoWebUrlHelper.RisingStonesAppId));

            var frontierUrl = Updates.UpdateLease?.FrontierUrl;
#if DEBUG || RELEASENOUPDATE
            // FALLBACK
            frontierUrl ??= "https://launcher.finalfantasyxiv.com/v650/index.html?rc_lang={0}&time={1}";
#endif

            Launcher = LauncherAppState.GlobalSteamTicket == null
                ? new(LauncherAppState.Steam, LauncherAppState.UniqueIdCache, CommonSettings.Instance, frontierUrl)
                : new(LauncherAppState.GlobalSteamTicket, LauncherAppState.UniqueIdCache, CommonSettings.Instance, frontierUrl);

            News = new NewsViewModel(
                Launcher,
                () => _settings,
                GetDispatcherOrNull,
                () => _shellService);
            NewsDetail = new NewsDetailViewModel(
                Launcher,
                GetDispatcherOrNull,
                () => _shellService);
            WorldStatus = new WorldStatusViewModel(
                () => _settings,
                GetDispatcherOrNull,
                () => _shellService);
            Activities = new ModernActivitiesViewModel(
                GetDispatcherOrNull,
                OpenSdoWebLinkAsync);
            ReloadHeadlinesRequested += () => _ = News.LoadHeadlinesAsync();

            var loginTypes = GuiLoginType.Get();
            if (AppServices.Platform.WeGameLogin == null && AccountManager?.Accounts.Any(a => a.IsWeGame) != true)
                loginTypes.RemoveAll(type => type.LoginType == LoginType.WeGameToken);
            LoginTypes = new ObservableCollection<GuiLoginType>(loginTypes);
            var initialLoginType = _settings.SelectedLoginType.GetValueOrDefault(LoginType.SdoSlide);
            _selectedLoginType = LoginTypes.FirstOrDefault(x => x.LoginType == initialLoginType) ?? LoginTypes.FirstOrDefault();

            WindowTitle = BuildWindowTitle();
            LoginCardTransitionerIndex = (int)LoginCard.MainPage;

            // Login status check is disabled for CN; default to Online so the world status icon stays active
            WorldStatusColor = WorldStatusColorState.Online;
            IsInjectMode = false;
            FfxivProcessCollection = new ObservableCollection<FfxivProcess>();

            // 初始化界面风格、现代模式主题色、壁纸列表（多选时每次启动随机挑选一张）与通知列表偏好
            _uiStyle = _settings.UiStyle.GetValueOrDefault(LauncherUiStyle.Classic);
            _modernThemeMode = _settings.ModernThemeMode.GetValueOrDefault(ModernThemeMode.Dark);
            _modernAccentColor = NormalizeModernAccentColor(_settings.ModernAccentColor);
            var initialCustomWallpapers = ModernWallpapers.ResolveCustomWallpapers(_settings);
            var initialSelectedWallpapers = ModernWallpapers.ResolveSelectedWallpapers(_settings, initialCustomWallpapers);
            _selectedModernWallpaperKeys = initialSelectedWallpapers;
            _activeModernWallpaperKey = ModernWallpapers.PickRandomOrSingle(initialSelectedWallpapers);
            var (initialWallpaperIndex, initialCustomPath) = ModernWallpapers.ExtractWallpaperTarget(
                _activeModernWallpaperKey,
                ModernWallpapers.NormalizeBuiltInIndex(_settings.ModernWallpaperIndex));
            _modernWallpaperIndex = initialWallpaperIndex;
            _modernCustomWallpaperPath = NormalizeCustomWallpaperPath(initialCustomPath);
            _modernCustomWallpaperStamp = BuildCustomWallpaperStamp(_modernCustomWallpaperPath);
            _modernNoticeListExpanded = _settings.ModernNoticeListExpanded == true;
            _modernNoticePosition = GetModernNoticePosition();
        }

        private static string BuildWindowTitle()
        {
            var title = "XIVLauncherCN";

#if !XL_NOAUTOUPDATE
            title += " v" + AppUtil.GetAssemblyVersion();
#else
            title += " " + AppUtil.GetGitHash();
#endif

#if !XL_NOAUTOUPDATE
            if (EnvironmentSettings.IsDisableUpdates)
#endif
            {
                title += " - UNSUPPORTED VERSION - NO UPDATES - COULD DO BAD THINGS";
            }

#if DEBUG
            title += " - Debugging";
#endif

            if (EnvironmentSettings.IsWine)
                title += " - Wine on Linux";

            return title;
        }

        public async Task InitializeAsync(bool isShiftHeld, bool isControlHeld, bool startInInjectMode = false)
        {
            try
            {
                startInInjectMode &= SupportsManualInjection;
                SettingsMigrator.ApplyDefaults(_settings);

                IsFastLogin = _settings.FastLogin;
                IsUseSid = _settings.UseWeGameSid ?? false;

                var savedAccount = AccountManager?.CurrentAccount;

                if (_settings.UniqueIdCacheEnabled && isControlHeld)
                {
                    LauncherAppState.UniqueIdCache?.Reset();
                    Console.Beep(523, 150); // Feedback without popup
                }

                var isAutoLoginDisabled = LauncherAppState.GlobalIsDisableAutologin || IsEnvNoAutoLogin();
                if (isAutoLoginDisabled)
                {
                    Log.Information("Autologin was disabled globally, saving into settings...");
                    _settings.AutologinEnabled = false;
                }
                else if (isShiftHeld)
                {
                    _settings.AutologinEnabled = false;
                }

                // 仅在传统模式下走历史自动登录流程（现代模式统一走下方静默进入大厅流程）；启动前需先加载大区列表
                if (!IsModernUi && !startInInjectMode && _settings.AutologinEnabled && savedAccount != null && !isShiftHeld && !isAutoLoginDisabled)
                {
                    if (_settings.GamePath?.Exists == true)
                    {
                        await LoadServersAsync().ConfigureAwait(false);
                        await RunOnUiThreadAsync(() => ApplyAccount(savedAccount, saveAsCurrent: false)).ConfigureAwait(false);
                        Log.Information("Engaging Autologin...");
                        await StartAutoLoginAsync(savedAccount).ConfigureAwait(false);
                        return;
                    }
                }

                if (_settings.GamePath?.Exists != true)
                {
                    var completed = _windowService.ShowFirstTimeSetup();
                    if (!completed)
                    {
                        _appLifetime.Exit(0);
                        return;
                    }

                    SettingsReloadRequested?.Invoke();
                }

                if (startInInjectMode)
                {
                    SwitchCard(LoginCard.InjectMode);
                }

                var willModernAutoSignIn = IsModernUi
                    && !startInInjectMode
                    && !isShiftHeld
                    && !isAutoLoginDisabled
                    && ShouldModernAutoSignIn(savedAccount);

                CancellationTokenSource autoLoginCts = null;
                if (willModernAutoSignIn)
                {
                    // 在窗口显示前切入登录中状态，避免启动瞬间闪现账号输入表单
                    await RunOnUiThreadAsync(() =>
                    {
                        LoginMessage = string.Empty;
                        IsLoadingDialogCancelVisible = false;
                        IsEnabled = false;
                        LoginCardTransitionerIndex = (int)LoginCard.Logining;
                        autoLoginCts = ResetLoginCts();
                        IsLoggingIn = true;
                    }).ConfigureAwait(false);
                }

                Log.Information("MainWindow initialized.");
                ActivateRequested?.Invoke();

                Task headlinesTask;
                if (willModernAutoSignIn)
                {
                    // 公告与服务器列表并行加载，自动登录完成后大厅内容立即可用
                    headlinesTask = News.LoadHeadlinesAsync();
                    try
                    {
                        await LoadServersAsync().ConfigureAwait(false);
                        await RunOnUiThreadAsync(() => ApplyAccount(savedAccount, saveAsCurrent: false)).ConfigureAwait(false);

                        if (autoLoginCts != null && !autoLoginCts.IsCancellationRequested)
                        {
                            await RunModernAutoSignInCoreAsync(savedAccount, autoLoginCts).ConfigureAwait(false);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warning(ex, "现代模式启动自动登录失败，已回退到登录界面");
                    }
                    finally
                    {
                        await RunOnUiThreadAsync(() =>
                        {
                            DisposeLoginCts();
                            LoginMessage = string.Empty;
                            SwitchCard(LoginCard.MainPage);
                            IsLoggingIn = false;
                            IsEnabled = true;
                        }).ConfigureAwait(false);

                        ActivateRequested?.Invoke();
                    }
                }
                else
                {
                    await LoadServersAsync().ConfigureAwait(false);

                    if (savedAccount != null)
                    {
                        await RunOnUiThreadAsync(() => ApplyAccount(savedAccount, saveAsCurrent: false)).ConfigureAwait(false);
                    }

                    // 仅对尚未保存任何账号的新用户默认勾选快速登录/保存密码；已有账号一律沿用用户自身的选择
                    if (IsModernUi && _settings.ModernAutoSignIn == null && savedAccount == null)
                    {
                        await RunOnUiThreadAsync(() => IsFastLogin = true).ConfigureAwait(false);
                    }

                    headlinesTask = News.LoadHeadlinesAsync();
                }

                if (IsModernUi)
                {
                    _ = Activities.LoadEventsAsync();
                }

                await headlinesTask.ConfigureAwait(false);
                await Troubleshooting.LogTroubleshootingAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error during MainWindow initialization");
            }
        }

        private Task StartAutoLoginAsync(XivAccount savedAccount)
        {
            return savedAccount.AccountType switch
            {
                XivAccountType.WeGame => TryLoginAsync(
                    // 入口统一为 WeGameToken; 是否复用已存 SID 由 Login 内部按"使用SID"(_settings.UseWeGameSid)判定。
                    // 用 UserName 作标识以便 Login 内部命中已存账号, 复用已保存的 SID 或 token。
                    LoginType.WeGameToken,
                    savedAccount.UserName,
                    null,
                    true,
                    AfterLoginAction.Start),
                _ => TryLoginAsync(
                    LoginType.AutoLoginSession,
                    savedAccount.LoginAccount,
                    savedAccount.AutoLoginSessionKey,
                    IsFastLogin,
                    AfterLoginAction.Start),
            };
        }

        public async Task LoadServersAsync()
        {
            var areas = new[] { new SdoArea { AreaName = "获取大区失败", Areaid = "-1" } };
            try
            {
                var fetched = await SdoArea.Get().ConfigureAwait(false);
                if (fetched != null && fetched.Length > 0)
                    areas = fetched;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Could not fetch SDO server list");
            }

            await RunOnUiThreadAsync(() =>
            {
                SdoAreas.Clear();
                foreach (var area in areas)
                {
                    SdoAreas.Add(area);
                }

                var savedIndex = _settings.SelectedServer.GetValueOrDefault(0);
                Area = (savedIndex >= 0 && savedIndex < SdoAreas.Count)
                    ? SdoAreas[savedIndex]
                    : SdoAreas.FirstOrDefault();
            }).ConfigureAwait(false);
        }

        public void ApplyAccount(XivAccount account, bool saveAsCurrent = true)
        {
            if (account == null)
                return;

            // 登录或启动更新检查进行中禁止切换账号，避免会话与目标账号错配
            if (saveAsCurrent && (IsLoggingIn || IsLaunchingGame))
                return;

            // 现代模式下点击当前已登录的账号时保持留在大厅，不退回登录页
            if (saveAsCurrent && IsCurrentModernLoggedInAccount(account))
                return;

            // 若当前处于“添加账号”进入的登录页，且用户点回了被挂起的原账号，直接恢复原会话返回大厅
            if (saveAsCurrent && IsModernUi && _suspendedModernSession != null && MatchesSuspendedModernAccount(account))
            {
                CancelModernAddAccount();
                return;
            }

            if (saveAsCurrent && AccountManager != null)
            {
                AccountManager.CurrentAccount = account;
            }

            // 现代模式下如已在登录成功态通过账号切换器换号，则退回登录界面以使用新账号重新认证
            if (saveAsCurrent && IsModernUi && IsModernLoggedIn)
            {
                _settings.ModernAutoSignIn = false;
                ResetModernSession(preserveSavedPasswordPlaceholder: false);
            }

            Username = account.UserName;
            IsFastLogin = account.AutoLogin;
            Area = SdoAreas.FirstOrDefault(x => x.AreaName == account.AreaName) ?? Area;
            Password = string.Empty;

            switch (account.AccountType)
            {
                case XivAccountType.Sdo:
                    if (account.Password is not null)
                    {
                        SelectLoginType(LoginType.SdoStatic);

                        // “不保存密码”会将密码清为空字符串，保留密码登录方式但不显示占位符。
                        if (account.Password.Length > 0)
                            Password = PresudoPassword;
                    }
                    else
                    {
                        SelectLoginType(LoginType.SdoSlide);
                    }
                    break;
                case XivAccountType.WeGame:
                    SelectLoginType(LoginType.WeGameToken);
                    // "使用SID"是全局设置(_settings.UseWeGameSid), 切换账号不改变它。
                    if (account.Password is not null)
                    {
                        Password = PresudoPassword;
                    }
                    break;
            }
        }

        private void SelectLoginType(LoginType loginType)
        {
            SelectedLoginType = LoginTypes.FirstOrDefault(x => x.LoginType == loginType) ?? LoginTypes.FirstOrDefault();
        }

        public PreserveWindowPosition.WindowPlacement? GetSavedWindowPlacement()
        {
            return _settings.MainWindowPlacement;
        }

        public void SaveWindowPlacement(PreserveWindowPosition.WindowPlacement placement)
        {
            _settings.MainWindowPlacement = placement;
        }

        public (int Width, int Height)? GetSavedModernWindowSize()
        {
            var width = _settings.ModernWindowWidth;
            var height = _settings.ModernWindowHeight;
            return width is > 0 && height is > 0 ? (width.Value, height.Value) : null;
        }

        public void SaveModernWindowSize(int width, int height)
        {
            if (width <= 0 || height <= 0
                || (_settings.ModernWindowWidth == width && _settings.ModernWindowHeight == height))
            {
                return;
            }

            _settings.ModernWindowWidth = width;
            _settings.ModernWindowHeight = height;
        }

        public bool GetModernNoticeListExpanded()
        {
            return _settings.ModernNoticeListExpanded == true;
        }

        public void SaveModernNoticeListExpanded(bool expanded)
        {
            ModernNoticeListExpanded = expanded;
            if ((_settings.ModernNoticeListExpanded ?? false) == expanded)
                return;

            _settings.ModernNoticeListExpanded = expanded;
        }

        public ModernNoticePosition GetModernNoticePosition()
        {
            var position = _settings.ModernNoticePosition.GetValueOrDefault(ModernNoticePosition.TopLeft);
            return Enum.IsDefined(position) ? position : ModernNoticePosition.TopLeft;
        }

        public void SaveModernNoticePosition(ModernNoticePosition position)
        {
            if (!Enum.IsDefined(position))
                position = ModernNoticePosition.TopLeft;

            ModernNoticePosition = position;
            if (_settings.ModernNoticePosition == position)
                return;

            _settings.ModernNoticePosition = position;
        }

        /// <summary>
        /// 从持久化设置中重新同步界面风格、明暗主题、强调色、壁纸与通知列表设置。
        /// </summary>
        public void RefreshUiAppearanceFromSettings()
        {
            var newStyle = _settings.UiStyle.GetValueOrDefault(LauncherUiStyle.Classic);
            var newTheme = _settings.ModernThemeMode.GetValueOrDefault(ModernThemeMode.Dark);
            var newAccent = NormalizeModernAccentColor(_settings.ModernAccentColor);
            var newCustomWallpapers = ModernWallpapers.ResolveCustomWallpapers(_settings);
            var newSelectedWallpapers = ModernWallpapers.ResolveSelectedWallpapers(_settings, newCustomWallpapers);
            var nextActiveKey = ResolveNextActiveWallpaperKey(_selectedModernWallpaperKeys, newSelectedWallpapers, _activeModernWallpaperKey);
            _selectedModernWallpaperKeys = newSelectedWallpapers;
            _activeModernWallpaperKey = nextActiveKey;
            var (newWallpaper, rawNewCustomWallpaper) = ModernWallpapers.ExtractWallpaperTarget(
                nextActiveKey,
                ModernWallpapers.NormalizeBuiltInIndex(_settings.ModernWallpaperIndex));
            var newCustomWallpaper = NormalizeCustomWallpaperPath(rawNewCustomWallpaper);
            var newCustomWallpaperStamp = BuildCustomWallpaperStamp(newCustomWallpaper);
            var newNoticeListExpanded = GetModernNoticeListExpanded();
            var newNoticePosition = GetModernNoticePosition();

            var switchedToModern = false;
            var changed = false;
            if (UiStyle != newStyle)
            {
                UiStyle = newStyle;
                if (newStyle == LauncherUiStyle.Classic && IsModernLoggedIn)
                {
                    ResetModernSession();
                }
                else if (newStyle == LauncherUiStyle.Modern && !IsModernLoggedIn)
                {
                    switchedToModern = true;
                }
                changed = true;
            }

            if (ModernThemeMode != newTheme)
            {
                ModernThemeMode = newTheme;
                changed = true;
            }

            if (!string.Equals(ModernAccentColor, newAccent, StringComparison.Ordinal))
            {
                ModernAccentColor = newAccent;
                changed = true;
            }

            if (ModernWallpaperIndex != newWallpaper)
            {
                ModernWallpaperIndex = newWallpaper;
                changed = true;
            }

            if (!string.Equals(ModernCustomWallpaperPath, newCustomWallpaper, StringComparison.Ordinal))
            {
                ModernCustomWallpaperPath = newCustomWallpaper;
                _modernCustomWallpaperStamp = newCustomWallpaperStamp;
                changed = true;
            }
            else if (!string.Equals(_modernCustomWallpaperStamp, newCustomWallpaperStamp, StringComparison.Ordinal))
            {
                // 同扩展名覆盖自定义壁纸时路径不变但文件内容已更新，仍需通知主视图重算壁纸缓存键并刷新
                _modernCustomWallpaperStamp = newCustomWallpaperStamp;
                OnPropertyChanged(nameof(ModernCustomWallpaperPath));
                changed = true;
            }

            if (ModernNoticeListExpanded != newNoticeListExpanded)
            {
                ModernNoticeListExpanded = newNoticeListExpanded;
            }

            if (ModernNoticePosition != newNoticePosition)
            {
                ModernNoticePosition = newNoticePosition;
            }

            AppServices.Fonts.ApplyFonts(_settings.CustomEnglishFont, _settings.CustomChineseFont);

            if (changed)
            {
                UiAppearanceChanged?.Invoke();
            }

            if (switchedToModern && !IsLoggingIn && !IsLaunchingGame && !IsInjectMode)
            {
                _ = Activities.LoadEventsAsync();
                var currentAccount = AccountManager?.CurrentAccount;
                if (ShouldModernAutoSignIn(currentAccount) && Area != null && Area.Areaid != "-1")
                {
                    _ = TryModernAutoSignInAsync(currentAccount);
                }
                else if (_settings.ModernAutoSignIn == null && currentAccount == null)
                {
                    IsFastLogin = true;
                }
            }
        }

        public void SwitchToModernUi()
        {
            if (IsModernUi)
                return;

            _settings.UiStyle = LauncherUiStyle.Modern;
            RefreshUiAppearanceFromSettings();
        }

        /// <summary>
        /// 在现代风格下切换深色/浅色主题并立即保存。
        /// </summary>
        public void ToggleModernThemeMode()
        {
            var next = ModernThemeMode == ModernThemeMode.Dark
                ? ModernThemeMode.Light
                : ModernThemeMode.Dark;

            ModernThemeMode = next;
            _settings.ModernThemeMode = next;
            UiAppearanceChanged?.Invoke();
        }

        /// <summary>
        /// 在现代风格下切换单张内置背景壁纸编号（1~12）并立即保存。
        /// </summary>
        public void SelectModernWallpaper(int index)
        {
            var normalized = ModernWallpapers.NormalizeBuiltInIndex(index);
            var key = ModernWallpapers.BuildBuiltInKey(normalized);
            if (_selectedModernWallpaperKeys.Count == 1
                && ModernWallpapers.KeyComparer.Equals(_activeModernWallpaperKey, key)
                && ModernWallpaperIndex == normalized
                && string.IsNullOrEmpty(ModernCustomWallpaperPath))
                return;

            _selectedModernWallpaperKeys = [key];
            _activeModernWallpaperKey = key;
            ModernWallpaperIndex = normalized;
            ModernCustomWallpaperPath = null;
            _modernCustomWallpaperStamp = null;

            using (_settings.BeginBatchUpdate())
            {
                _settings.ModernWallpaperIndex = normalized;
                _settings.ModernCustomWallpaperPath = null;
                _settings.ModernSelectedWallpapers = [key];
            }

            UiAppearanceChanged?.Invoke();
        }

        private async Task RefreshContentAsync()
        {
            await RunOnUiThreadAsync(() => IsRefreshingContent = true).ConfigureAwait(false);
            try
            {
                await Task.WhenAll(
                    News.LoadHeadlinesAsync(),
                    Activities.LoadEventsAsync(),
                    LoadServersAsync()).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "刷新现代主题公告与服务器列表失败");
            }
            finally
            {
                await RunOnUiThreadAsync(() => IsRefreshingContent = false).ConfigureAwait(false);
            }
        }

        private static string NormalizeModernAccentColor(string? accentColor) =>
            ModernAccentColors.Normalize(accentColor);

        private static string ResolveNextActiveWallpaperKey(
            IReadOnlyList<string> previousSelected,
            IReadOnlyList<string> currentSelected,
            string currentActive)
        {
            var previousSet = new HashSet<string>(previousSelected, ModernWallpapers.KeyComparer);
            var currentSet = new HashSet<string>(currentSelected, ModernWallpapers.KeyComparer);

            string newlyAdded = null;
            foreach (var key in currentSelected)
            {
                if (!previousSet.Contains(key))
                    newlyAdded = key;
            }

            // 当前展示的壁纸已不在新列表中时，优先展示新选中的壁纸，否则从新列表中挑选
            if (!currentSet.Contains(currentActive))
                return newlyAdded ?? ModernWallpapers.PickRandomOrSingle(currentSelected);

            // 用户主动新增了壁纸时，立即切换至最新选中的壁纸以提供直观反馈；未改壁纸或仅取消其他壁纸时不重抽
            if (newlyAdded != null)
                return newlyAdded;

            return currentActive;
        }

        private static string NormalizeCustomWallpaperPath(string path)
        {
            return string.IsNullOrWhiteSpace(path) ? null : path.Trim();
        }

        private static string BuildCustomWallpaperStamp(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;

            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length <= 0)
                    return null;

                return $"{info.FullName}|{info.LastWriteTimeUtc.Ticks}|{info.Length}";
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "读取自定义壁纸文件版本信息失败: {WallpaperPath}", path);
                return null;
            }
        }

        private void OpenWorldStatus()
        {
            var url = WorldStatusClient.GetBrowserUrl(
                _settings.Language.GetValueOrDefault(ClientLanguage.ChineseSimplified));
            _shellService.OpenUrl(url);
        }

        private void BringSelectedProcessToFront()
        {
            if (SelectedProcess != null)
                AppUtil.BringProcessMainWindowToFront(SelectedProcess.ProcessId);
        }

        private Task ExecuteFakeStartAsync()
        {
            return StartGameAndAddon(new Launcher.LoginResult
            {
                OauthLogin = new Launcher.OauthLoginResult
                {
                    MaxExpansion = 5,
                    Playable = true,
                    Region = 0,
                    SessionId = "0",
                    TermsAccepted = true,
                    SndaId = "114514",
                },
                State = Launcher.LoginState.Ok,
                UniqueId = "0"
            }, false, false, false, false);
        }

        public void SwitchCard(LoginCard card)
        {
            void Apply()
            {
                CancelLogin();
                LoginCardTransitionerIndex = (int)card;
                IsInjectMode = card == LoginCard.InjectMode;

                if (IsInjectMode)
                {
                    StartProcessPolling();
                }
                else
                {
                    StopProcessPolling();
                }
            }

            var dispatcher = GetDispatcherOrNull();
            if (dispatcher != null && !dispatcher.CheckAccess())
                dispatcher.Invoke(Apply);
            else
                Apply();
        }

        public bool CanClose()
        {
            return !IsLoggingIn && !IsLaunchingGame;
        }

        /// <summary>
        /// 退出当前现代模式已登录会话，返回登录界面供切换账号使用。
        /// </summary>
        public void SwitchModernAccount()
        {
            if (IsLoggingIn || IsLaunchingGame)
                return;

            // 主动退出/切换账号后关闭下次自动登录，直到用户重新成功登录
            _settings.ModernAutoSignIn = false;
            ResetModernSession();
            SwitchCard(LoginCard.MainPage);
        }

        public void OnPasswordPreferenceChanged(XivAccount account)
        {
            if (MatchesSuspendedModernAccount(account))
                _suspendedModernSession = _suspendedModernSession with { IsFastLogin = account.AutoLogin };

            if (!MatchesCurrentFormAccount(account) && !IsCurrentModernLoggedInAccount(account))
                return;

            IsFastLogin = account.AutoLogin;
            if (!IsFastLogin && Password == PresudoPassword)
                Password = string.Empty;
        }

        /// <summary>
        /// 响应账号管理器删除账号事件：
        /// 1. 若删除的是当前现代模式已登录账号，立即清理会话退回登录页；
        /// 2. 若未登录（例如退出登录后）或传统模式下删除了当前表单展示的账号，一并清除残留的占位密码。
        /// </summary>
        public void OnAccountRemoved(XivAccount removedAccount)
        {
            if (removedAccount == null)
                return;

            if (IsModernLoggedIn)
            {
                var matchesPinned = !string.IsNullOrEmpty(_modernAccountId)
                    && string.Equals(removedAccount.Id, _modernAccountId, StringComparison.Ordinal);
                var matchesSndaId = string.IsNullOrEmpty(_modernAccountId)
                    && !string.IsNullOrEmpty(_modernAccountSndaId)
                    && string.Equals(removedAccount.SndaId, _modernAccountSndaId, StringComparison.Ordinal);

                if (matchesPinned || matchesSndaId)
                {
                    _settings.ModernAutoSignIn = false;
                    ResetModernSession(preserveSavedPasswordPlaceholder: false);
                    return;
                }
            }

            if (_suspendedModernSession != null && MatchesSuspendedModernAccount(removedAccount))
            {
                _suspendedModernSession = null;
                IsModernAddingAccount = false;
            }

            if (Password == PresudoPassword && MatchesCurrentFormAccount(removedAccount))
            {
                Password = string.Empty;
            }
        }

        private bool MatchesCurrentFormAccount(XivAccount account)
        {
            if (account == null || string.IsNullOrWhiteSpace(Username))
                return false;

            if (!string.Equals(account.UserName, Username, StringComparison.Ordinal))
                return false;

            var formAccountType = CurrentLoginType switch
            {
                LoginType.SdoStatic or LoginType.SdoSlide or LoginType.SdoQrCode => XivAccountType.Sdo,
                LoginType.WeGameToken or LoginType.WeGameSid => XivAccountType.WeGame,
                _ => (XivAccountType?)null,
            };

            return formAccountType.HasValue && account.AccountType == formAccountType.Value;
        }

        /// <summary>
        /// 开启新的现代模式登录会话代次，并取消旧会话的在途网页免登请求。
        /// </summary>
        private void BeginNewModernSession()
        {
            CancellationTokenSource previousCts;
            lock (_modernSessionLock)
            {
                previousCts = _modernSessionCts;
                _modernSessionCts = new CancellationTokenSource();
                _modernSessionVersion++;
            }

            CancelModernSessionCts(previousCts);
        }

        /// <summary>
        /// 使当前现代模式登录会话失效，并取消所有绑定该会话的在途异步操作。
        /// </summary>
        private void InvalidateModernSession()
        {
            CancellationTokenSource previousCts;
            lock (_modernSessionLock)
            {
                previousCts = _modernSessionCts;
                _modernSessionCts = null;
                _modernSessionVersion++;
            }

            CancelModernSessionCts(previousCts);
        }

        private static void CancelModernSessionCts(CancellationTokenSource cts)
        {
            if (cts == null)
                return;

            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private sealed record SuspendedModernSession(
            Launcher.LoginResult LoginResult,
            DateTime LoginObtainedAtUtc,
            string AccountId,
            string SndaId,
            string AccountSummary,
            byte[] AvatarBytes,
            XivAccount CurrentAccount,
            string Username,
            bool IsFastLogin,
            SdoArea Area,
            GuiLoginType LoginType,
            string CheckedGamePath,
            string CheckedAreaId);

        private SuspendedModernSession _suspendedModernSession;

        public string CurrentModernLoggedInAccountId =>
            IsModernUi && IsModernLoggedIn
                ? (!string.IsNullOrEmpty(_modernAccountId) ? _modernAccountId : AccountManager?.CurrentAccount?.Id)
                : null;

        public bool IsCurrentModernLoggedInAccount(XivAccount account)
        {
            if (!IsModernUi || !IsModernLoggedIn || account == null)
                return false;

            if (!string.IsNullOrEmpty(_modernAccountId) && !string.IsNullOrEmpty(account.Id))
                return string.Equals(_modernAccountId, account.Id, StringComparison.Ordinal);

            if (!string.IsNullOrEmpty(_modernAccountSndaId) && !string.IsNullOrEmpty(account.SndaId))
                return string.Equals(_modernAccountSndaId, account.SndaId, StringComparison.Ordinal);

            return AccountManager?.CurrentAccount != null
                && string.Equals(AccountManager.CurrentAccount.Id, account.Id, StringComparison.Ordinal);
        }

        private bool MatchesSuspendedModernAccount(XivAccount account)
        {
            var suspended = _suspendedModernSession;
            if (suspended == null || account == null)
                return false;

            if (!string.IsNullOrEmpty(suspended.AccountId) && !string.IsNullOrEmpty(account.Id))
                return string.Equals(suspended.AccountId, account.Id, StringComparison.Ordinal);

            if (!string.IsNullOrEmpty(suspended.SndaId) && !string.IsNullOrEmpty(account.SndaId))
                return string.Equals(suspended.SndaId, account.SndaId, StringComparison.Ordinal);

            return suspended.CurrentAccount != null
                && string.Equals(suspended.CurrentAccount.Id, account.Id, StringComparison.Ordinal);
        }

        /// <summary>
        /// 现代模式专用：从已登录大厅点击“添加账号”进入登录页；保留原会话快照，支持取消后无缝返回原账号。
        /// </summary>
        public void BeginModernAddAccount()
        {
            if (!IsModernUi || !IsModernLoggedIn || IsLoggingIn || IsLaunchingGame)
                return;

            _suspendedModernSession = new SuspendedModernSession(
                _modernLoginResult,
                _modernLoginObtainedAtUtc,
                _modernAccountId,
                _modernAccountSndaId,
                ModernLoggedInAccountSummary,
                ModernAccountAvatarBytes,
                AccountManager?.CurrentAccount,
                Username,
                IsFastLogin,
                Area,
                SelectedLoginType,
                _modernCheckedGamePath,
                _modernCheckedAreaId);

            // 暂停旧会话异步回调，但保留凭据对象以便取消时立即恢复
            InvalidateModernSession();
            IsModernAddingAccount = true;
            IsModernLoggedIn = false;

            Username = string.Empty;
            Password = string.Empty;
            IsFastLogin = true;
            SwitchCard(LoginCard.MainPage);
        }

        /// <summary>
        /// 现代模式专用：取消“添加账号”，恢复进入登录页前的原已登录账号会话。
        /// </summary>
        public void CancelModernAddAccount()
        {
            if (IsLoggingIn || IsLaunchingGame)
                return;

            var snapshot = _suspendedModernSession;
            _suspendedModernSession = null;
            IsModernAddingAccount = false;

            if (snapshot == null || !IsModernUi)
                return;

            BeginNewModernSession();
            _modernLoginResult = snapshot.LoginResult;
            _modernLoginObtainedAtUtc = snapshot.LoginObtainedAtUtc;
            _modernAccountId = snapshot.AccountId;
            _modernAccountSndaId = snapshot.SndaId;
            _modernCheckedGamePath = snapshot.CheckedGamePath;
            _modernCheckedAreaId = snapshot.CheckedAreaId;
            ModernLoggedInAccountSummary = snapshot.AccountSummary;
            ModernAccountAvatarBytes = snapshot.AvatarBytes;

            if (AccountManager != null && snapshot.CurrentAccount != null)
                AccountManager.CurrentAccount = snapshot.CurrentAccount;

            Username = snapshot.Username;
            IsFastLogin = snapshot.IsFastLogin;
            if (snapshot.Area != null)
                Area = snapshot.Area;
            if (snapshot.LoginType != null)
                SelectedLoginType = snapshot.LoginType;
            Password = HasSavedPasswordForCurrentForm() ? PresudoPassword : string.Empty;

            SwitchCard(LoginCard.MainPage);
            IsModernLoggedIn = true;
        }

        /// <summary>
        /// 清理现代模式缓存的登录凭据与界面状态。
        /// 始终清除内存中的明文密码；若当前账号已保存密码且勾选“保存密码”，则回填占位掩码以保持界面与实际登录行为一致。
        /// </summary>
        private void ResetModernSession(bool preserveSavedPasswordPlaceholder = true)
        {
            InvalidateModernSession();
            _suspendedModernSession = null;
            IsModernAddingAccount = false;
            _modernLoginResult = null;
            _modernLoginObtainedAtUtc = default;
            _modernAccountId = null;
            _modernAccountSndaId = null;
            ClearModernUpdateCheckedState();
            Password = preserveSavedPasswordPlaceholder && HasSavedPasswordForCurrentForm()
                ? PresudoPassword
                : string.Empty;
            IsModernLoggedIn = false;
            ModernLoggedInAccountSummary = string.Empty;
            ModernAccountAvatarBytes = null;
        }

        private bool HasSavedPasswordForCurrentForm()
        {
            if (!IsFastLogin || AccountManager?.Accounts == null || string.IsNullOrWhiteSpace(Username))
                return false;

            var accountType = CurrentLoginType switch
            {
                LoginType.SdoStatic => XivAccountType.Sdo,
                LoginType.WeGameToken or LoginType.WeGameSid => XivAccountType.WeGame,
                _ => (XivAccountType?)null,
            };

            if (!accountType.HasValue)
                return false;

            var saved = AccountManager.Accounts.FirstOrDefault(
                x => x.UserName == Username && x.AccountType == accountType.Value);
            return !string.IsNullOrEmpty(saved?.Password);
        }

        public void OnWindowClosed()
        {
            _isWindowClosed = true;
            InvalidateModernSession();
            News.Dispose();
            NewsDetail.Dispose();
            WorldStatus.Dispose();
            Activities.Dispose();
            StopProcessPolling();
            CancelLogin();
            DisposeLoginCts();
            _appLifetime.Shutdown();
        }

        private IUiDispatcher GetDispatcherOrNull()
        {
            return _dispatcherOverride ?? (AppServices.IsInitialized ? AppServices.Dispatcher : null);
        }

        private Task RunOnUiThreadAsync(Action action)
        {
            var dispatcher = GetDispatcherOrNull();
            if (dispatcher == null || dispatcher.CheckAccess())
            {
                action();
                return Task.CompletedTask;
            }

            return dispatcher.InvokeAsync(action);
        }

        #region Commands

        public IAsyncRelayCommand StartLoginCommand { get; set; }

        public IAsyncRelayCommand LoginNoStartCommand { get; set; }

        public IAsyncRelayCommand LoginNoDalamudCommand { get; set; }

        public IAsyncRelayCommand LoginNoPluginsCommand { get; set; }

        public IAsyncRelayCommand LoginNoThirdCommand { get; set; }

        public IAsyncRelayCommand LoginRepairCommand { get; set; }

        public IRelayCommand LoginCancelCommand { get; set; }

        public IAsyncRelayCommand LoginForceQRCommand { get; set; }

        public IRelayCommand InjectModeSwitchCommand { get; set; }

        public IAsyncRelayCommand InjectGameCommand { get; set; }

        public IRelayCommand SubmitCaptchaCommand { get; set; }

        public IRelayCommand WorldStatusCommand { get; }

        public IRelayCommand BackToLoginCommand { get; }

        public IRelayCommand BringToFrontCommand { get; }

        public IRelayCommand CancelQueueCommand { get; }

        public IAsyncRelayCommand FakeStartCommand { get; }

        public IRelayCommand ToggleModernThemeModeCommand { get; }

        public IAsyncRelayCommand RefreshContentCommand { get; }

        public IAsyncRelayCommand ModernSignInCommand { get; }

        public IAsyncRelayCommand ModernLaunchGameCommand { get; }

        public IAsyncRelayCommand ModernLaunchNoStartCommand { get; }

        public IAsyncRelayCommand ModernLaunchNoDalamudCommand { get; }

        public IAsyncRelayCommand ModernLaunchNoPluginsCommand { get; }

        public IAsyncRelayCommand ModernLaunchNoThirdCommand { get; }

        public IAsyncRelayCommand ModernLaunchRepairCommand { get; }

        public IRelayCommand ModernSwitchAccountCommand { get; }

        public IRelayCommand CancelModernAddAccountCommand { get; }

        public IAsyncRelayCommand OpenRechargeCenterCommand { get; }

        public IAsyncRelayCommand OpenItemShopCommand { get; }

        public IAsyncRelayCommand OpenRisingStonesCommand { get; }

        private void NotifyLoginCommandsCanExecuteChanged()
        {
            void Notify()
            {
                StartLoginCommand?.NotifyCanExecuteChanged();
                LoginNoStartCommand?.NotifyCanExecuteChanged();
                LoginNoDalamudCommand?.NotifyCanExecuteChanged();
                LoginNoPluginsCommand?.NotifyCanExecuteChanged();
                LoginNoThirdCommand?.NotifyCanExecuteChanged();
                LoginRepairCommand?.NotifyCanExecuteChanged();
                LoginForceQRCommand?.NotifyCanExecuteChanged();
                InjectModeSwitchCommand?.NotifyCanExecuteChanged();
                ModernSignInCommand?.NotifyCanExecuteChanged();
                ModernLaunchGameCommand?.NotifyCanExecuteChanged();
                ModernLaunchNoStartCommand?.NotifyCanExecuteChanged();
                ModernLaunchNoDalamudCommand?.NotifyCanExecuteChanged();
                ModernLaunchNoPluginsCommand?.NotifyCanExecuteChanged();
                ModernLaunchNoThirdCommand?.NotifyCanExecuteChanged();
                ModernLaunchRepairCommand?.NotifyCanExecuteChanged();
                ModernSwitchAccountCommand?.NotifyCanExecuteChanged();
                CancelModernAddAccountCommand?.NotifyCanExecuteChanged();
            }

            var dispatcher = GetDispatcherOrNull();
            if (dispatcher != null && !dispatcher.CheckAccess())
                dispatcher.Post(Notify);
            else
                Notify();
        }

        private void NotifyInjectCommandCanExecuteChanged()
        {
            void Notify()
            {
                InjectGameCommand?.NotifyCanExecuteChanged();
            }

            var dispatcher = GetDispatcherOrNull();
            if (dispatcher != null && !dispatcher.CheckAccess())
                dispatcher.Post(Notify);
            else
                Notify();
        }

        #endregion

        #region Bindings

        private string _windowTitle;
        public string WindowTitle
        {
            get => _windowTitle;
            private set => SetProperty(ref _windowTitle, value);
        }

        private bool _isLoggingIn;
        public bool IsLoggingIn
        {
            get => _isLoggingIn;
            set
            {
                if (SetProperty(ref _isLoggingIn, value))
                {
                    OnPropertyChanged(nameof(CanSwitchAccount));
                    NotifyLoginCommandsCanExecuteChanged();
                }
            }
        }

        private bool _isLaunchingGame;
        public bool IsLaunchingGame
        {
            get => _isLaunchingGame;
            set
            {
                if (SetProperty(ref _isLaunchingGame, value))
                {
                    OnPropertyChanged(nameof(CanSwitchAccount));
                    OnPropertyChanged(nameof(IsPreparingRuntime));
                    OnPropertyChanged(nameof(LobbyTitle));
                    NotifyLoginCommandsCanExecuteChanged();
                }
            }
        }

        public bool SupportsManualInjection => OperatingSystem.IsWindows();
        public string LobbyTitle => IsPreparingRuntime ? string.Empty : WindowTitle;
        public bool IsPreparingRuntime => IsLaunchingGame && !string.IsNullOrEmpty(LoginMessage) && AppServices.Platform.GameRuntime != null;

        public bool CanSwitchAccount => !IsLoggingIn && !IsLaunchingGame;

        private bool _isRefreshingContent;
        public bool IsRefreshingContent
        {
            get => _isRefreshingContent;
            private set => SetProperty(ref _isRefreshingContent, value);
        }

        private bool _isModernAddingAccount;
        public bool IsModernAddingAccount
        {
            get => _isModernAddingAccount;
            private set
            {
                if (SetProperty(ref _isModernAddingAccount, value))
                    CancelModernAddAccountCommand?.NotifyCanExecuteChanged();
            }
        }

        private bool _isModernLoggedIn;
        public bool IsModernLoggedIn
        {
            get => _isModernLoggedIn;
            private set
            {
                if (SetProperty(ref _isModernLoggedIn, value))
                {
                    NotifyLoginCommandsCanExecuteChanged();
                }
            }
        }

        private string _modernLoggedInAccountSummary = string.Empty;
        public string ModernLoggedInAccountSummary
        {
            get => _modernLoggedInAccountSummary;
            private set => SetProperty(ref _modernLoggedInAccountSummary, value);
        }

        private byte[] _modernAccountAvatarBytes;
        public byte[] ModernAccountAvatarBytes
        {
            get => _modernAccountAvatarBytes;
            private set => SetProperty(ref _modernAccountAvatarBytes, value);
        }

        private bool _isInjecting;
        public bool IsInjecting
        {
            get => _isInjecting;
            set
            {
                if (SetProperty(ref _isInjecting, value))
                {
                    NotifyInjectCommandCanExecuteChanged();
                }
            }
        }

        private string _password;
        public string Password
        {
            get => _password;
            set => SetProperty(ref _password, value);
        }

        private bool _isAutoLogin;
        public bool IsAutoLogin
        {
            get => _isAutoLogin;
            set => SetProperty(ref _isAutoLogin, value);
        }

        private bool _isFastLogin;
        public bool IsFastLogin
        {
            get => _isFastLogin;
            set => SetProperty(ref _isFastLogin, value);
        }

        // "使用SID"登录: 抓 token 换票后保存/复用换出的 SID (LoginBySid)。
        private bool _isUseSid;
        public bool IsUseSid
        {
            get => _isUseSid;
            set => SetProperty(ref _isUseSid, value);
        }

        private bool _isOtp;
        public bool IsOtp
        {
            get => _isOtp;
            set => SetProperty(ref _isOtp, value);
        }

        private bool _isSteam;
        public bool IsSteam
        {
            get => _isSteam;
            set => SetProperty(ref _isSteam, value);
        }

        private string _username;
        public string Username
        {
            get => _username;
            set
            {
                // 用户名变更时清除旧账号残留的密码占位符，保留用户手动输入的真实密码
                if (SetProperty(ref _username, value) && Password == PresudoPassword)
                {
                    Password = string.Empty;
                }
            }
        }

        private GuiLoginType _selectedLoginType;
        public GuiLoginType SelectedLoginType
        {
            get => _selectedLoginType;
            set
            {
                if (SetProperty(ref _selectedLoginType, value))
                {
                    if (value != null)
                    {
                        _settings.SelectedLoginType = value.LoginType;
                    }

                    Password = string.Empty;
                    OnPropertyChanged(nameof(GuiLoginType));
                    NotifyLoginTypeComputedProperties();
                }
            }
        }

        public GuiLoginType GuiLoginType
        {
            get => SelectedLoginType;
            set => SelectedLoginType = value;
        }

        private LoginType CurrentLoginType => SelectedLoginType?.LoginType ?? LoginType.SdoSlide;

        public bool IsUsernameVisible => CurrentLoginType != LoginType.SdoQrCode;

        public bool IsPasswordVisible => CurrentLoginType == LoginType.SdoStatic;

        public bool IsFastLoginVisible => true;

        public bool IsUseSidVisible => CurrentLoginType == LoginType.WeGameToken;

        public string FastLoginLabel => CurrentLoginType is LoginType.SdoStatic or LoginType.WeGameToken
            ? "保存密码"
            : "快速登录";

        public string UsernameHint => CurrentLoginType switch
        {
            LoginType.WeGameToken => AppServices.Platform.WeGameLogin != null ? "SndaId (可留空, 自动抓取)" : "已保存的 WeGame 账号",
            _ => "盛趣账号",
        };

        public string PasswordHint => "密码";

        private void NotifyLoginTypeComputedProperties()
        {
            OnPropertyChanged(nameof(IsUsernameVisible));
            OnPropertyChanged(nameof(IsPasswordVisible));
            OnPropertyChanged(nameof(IsFastLoginVisible));
            OnPropertyChanged(nameof(IsUseSidVisible));
            OnPropertyChanged(nameof(FastLoginLabel));
            OnPropertyChanged(nameof(UsernameHint));
            OnPropertyChanged(nameof(PasswordHint));
        }

        private SdoArea _area;
        public SdoArea Area
        {
            get => _area;
            set
            {
                var previous = _area;
                _area = value;
                Log.Debug("Area Change:{OldArea} -> {NewArea}", previous, value);
                OnPropertyChanged(nameof(Area));

                if (value != null)
                {
                    var index = SdoAreas.IndexOf(value);
                    if (index >= 0)
                    {
                        _settings.SelectedServer = index;
                    }
                }
            }
        }

        private bool _isEnabled;
        public bool IsEnabled
        {
            get => _isEnabled;
            set => SetProperty(ref _isEnabled, value);
        }

        private int _loginCardTransitionerIndex;
        public int LoginCardTransitionerIndex
        {
            get => _loginCardTransitionerIndex;
            set => SetProperty(ref _loginCardTransitionerIndex, value);
        }

        private bool _isLoadingDialogOpen;
        public bool IsLoadingDialogOpen
        {
            get => _isLoadingDialogOpen;
            set => SetProperty(ref _isLoadingDialogOpen, value);
        }

        private bool _isLoadingDialogCancelVisible;
        public bool IsLoadingDialogCancelVisible
        {
            get => _isLoadingDialogCancelVisible;
            set => SetProperty(ref _isLoadingDialogCancelVisible, value);
        }

        private string _loadingDialogMessage;
        public string LoadingDialogMessage
        {
            get => _loadingDialogMessage;
            set => SetProperty(ref _loadingDialogMessage, value);
        }

        private string _loginMessage;
        public string LoginMessage
        {
            get => _loginMessage;
            set
            {
                if (SetProperty(ref _loginMessage, value))
                {
                    OnPropertyChanged(nameof(IsPreparingRuntime));
                    OnPropertyChanged(nameof(LobbyTitle));
                }
            }
        }

        private WorldStatusColorState _worldStatusColor = WorldStatusColorState.Online;
        public WorldStatusColorState WorldStatusColor
        {
            get => _worldStatusColor;
            set => SetProperty(ref _worldStatusColor, value);
        }

        private byte[] _qrCodeBytes;
        public byte[] QrCodeBytes
        {
            get => _qrCodeBytes;
            set => SetProperty(ref _qrCodeBytes, value);
        }

        private string _captchaCode;
        public string CaptchaCode
        {
            get => _captchaCode;
            set => SetProperty(ref _captchaCode, value);
        }

        // Completed by SubmitCaptchaCommand (or cancelled via loginCts) while a staticLogin captcha is shown.
        private TaskCompletionSource<string> _captchaTcs;

        private bool _isInjectMode;
        public bool IsInjectMode
        {
            get => _isInjectMode;
            set => SetProperty(ref _isInjectMode, value);
        }

        private ObservableCollection<FfxivProcess> _ffxivProcessCollection;
        public ObservableCollection<FfxivProcess> FfxivProcessCollection
        {
            get => _ffxivProcessCollection;
            set => SetProperty(ref _ffxivProcessCollection, value);
        }

        private FfxivProcess _selectedProcess;
        public FfxivProcess SelectedProcess
        {
            get => _selectedProcess;
            set => SetProperty(ref _selectedProcess, value);
        }

        private LauncherUiStyle _uiStyle;
        public LauncherUiStyle UiStyle
        {
            get => _uiStyle;
            private set
            {
                if (SetProperty(ref _uiStyle, value))
                {
                    OnPropertyChanged(nameof(IsModernUi));
                    OnPropertyChanged(nameof(IsClassicUi));
                }
            }
        }

        public bool IsModernUi => UiStyle == LauncherUiStyle.Modern;

        public bool IsClassicUi => UiStyle == LauncherUiStyle.Classic;

        private ModernThemeMode _modernThemeMode;
        public ModernThemeMode ModernThemeMode
        {
            get => _modernThemeMode;
            private set
            {
                if (SetProperty(ref _modernThemeMode, value))
                {
                    OnPropertyChanged(nameof(IsModernDarkTheme));
                    OnPropertyChanged(nameof(IsModernLightTheme));
                }
            }
        }

        public bool IsModernDarkTheme => ModernThemeMode == ModernThemeMode.Dark;

        public bool IsModernLightTheme => ModernThemeMode == ModernThemeMode.Light;

        private string _modernAccentColor = ModernAccentColors.Default;
        public string ModernAccentColor
        {
            get => _modernAccentColor;
            private set => SetProperty(ref _modernAccentColor, value);
        }

        private List<string> _selectedModernWallpaperKeys = [ModernWallpapers.BuildBuiltInKey(ModernWallpapers.DefaultBuiltInIndex)];
        private string _activeModernWallpaperKey = ModernWallpapers.BuildBuiltInKey(ModernWallpapers.DefaultBuiltInIndex);

        private int _modernWallpaperIndex = ModernWallpapers.DefaultBuiltInIndex;
        public int ModernWallpaperIndex
        {
            get => _modernWallpaperIndex;
            private set => SetProperty(ref _modernWallpaperIndex, value);
        }

        private string _modernCustomWallpaperPath;
        private string _modernCustomWallpaperStamp;
        public string ModernCustomWallpaperPath
        {
            get => _modernCustomWallpaperPath;
            private set => SetProperty(ref _modernCustomWallpaperPath, value);
        }

        private bool _modernNoticeListExpanded;
        public bool ModernNoticeListExpanded
        {
            get => _modernNoticeListExpanded;
            private set => SetProperty(ref _modernNoticeListExpanded, value);
        }

        private ModernNoticePosition _modernNoticePosition = ModernNoticePosition.TopLeft;
        public ModernNoticePosition ModernNoticePosition
        {
            get => _modernNoticePosition;
            private set => SetProperty(ref _modernNoticePosition, value);
        }

        public string ModernVersionText => $"XIVLauncherCN v{AppUtil.GetAssemblyVersion()}";

        #endregion

        #region Localization

        private void SetupLoc()
        {
            LoginUsernameLoc = Loc.Localize("LoginBoxUsername", "Username");
            LoginPasswordLoc = Loc.Localize("LoginBoxPassword", "Password");
            AutoLoginLoc = Loc.Localize("LoginBoxAutoLogin", "Log in automatically");
            OtpLoc = Loc.Localize("LoginBoxOtp", "Use One-Time-Passwords");
            SteamLoc = Loc.Localize("LoginBoxSteam", "Use Steam service account");
            LoginLoc = Loc.Localize("LoginBoxLogin", "Log in");
            LoginNoStartLoc = Loc.Localize("LoginBoxNoStartLogin", "Update without starting");
            LoginRepairLoc = Loc.Localize("LoginBoxRepairLogin", "Repair game files");
            LoginTooltipLoc = Loc.Localize("LoginBoxLoginTooltip", "Log in with the provided credentials");
            LoginNoDalamudLoc = Loc.Localize("LoginBoxNoDalamudLogin", "Start w/o Dalamud");
            LoginNoPluginsLoc = Loc.Localize("LoginBoxNoPluginLogin", "Start w/o any Plugins");
            LoginNoThirdLoc = Loc.Localize("LoginBoxNoThirdLogin", "Start w/o Custom Repo Plugins");
            LaunchOptionsLoc = Loc.Localize("LoginBoxLaunchOptions", "Additional launch options");
            WaitingForMaintenanceLoc = Loc.Localize("LoginBoxWaitingForMaint", "Waiting for maintenance to be over...");
            CancelWithShortcutLoc = Loc.Localize("CancelWithShortcut", "_Cancel");
            OpenAccountSwitcherLoc = Loc.Localize("OpenAccountSwitcher", "Open Account Switcher");
            SettingsLoc = Loc.Localize("Settings", "Settings");
            WorldStatusLoc = Loc.Localize("WorldStatus", "World Status");
            MaintenanceQueue = Loc.Localize("MaintenanceQueue", "Wait for maintenance to be over");
            IsLoggingInLoc = Loc.Localize("LoadingDialogIsLoggingIn", "Logging in...");
        }

        public string LoginUsernameLoc { get; private set; }
        public string LoginPasswordLoc { get; private set; }
        public string AutoLoginLoc { get; private set; }
        public string OtpLoc { get; private set; }
        public string SteamLoc { get; private set; }
        public string LoginLoc { get; private set; }
        public string LoginNoStartLoc { get; private set; }
        public string LoginNoDalamudLoc { get; private set; }
        public string LoginNoPluginsLoc { get; private set; }
        public string LoginNoThirdLoc { get; private set; }
        public string LoginRepairLoc { get; private set; }
        public string WaitingForMaintenanceLoc { get; private set; }
        public string CancelWithShortcutLoc { get; private set; }
        public string LoginTooltipLoc { get; private set; }
        public string LaunchOptionsLoc { get; private set; }
        public string OpenAccountSwitcherLoc { get; private set; }
        public string SettingsLoc { get; private set; }
        public string WorldStatusLoc { get; private set; }
        public string MaintenanceQueue { get; private set; }
        public string IsLoggingInLoc { get; private set; }

        #endregion
    }
}
