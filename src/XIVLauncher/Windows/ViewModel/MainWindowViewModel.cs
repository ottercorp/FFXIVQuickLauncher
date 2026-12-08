using System;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using CheapLoc;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using XIVLauncher.Accounts;
using XIVLauncher.Common.Game;
using XIVLauncher.PlatformAbstractions;
using XIVLauncher.Services;
using XIVLauncher.Settings;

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

        private readonly ILauncherSettingsV3 _settingsOverride;
        private readonly IDialogService _dialogServiceOverride;
        private readonly IUiDispatcher _dispatcherOverride;
        private readonly IAppLifetime _appLifetimeOverride;
        private readonly IFilePickerService _filePickerServiceOverride;
        private readonly IWindowService _windowServiceOverride;
        private readonly IShellService _shellServiceOverride;

        private ILauncherSettingsV3 _settings => _settingsOverride ?? App.Settings;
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

        public Launcher Launcher { get; private set; }

        public AccountManager AccountManager { get; private set; } = App.AccountManager;

        public event Action ActivateRequested;
        public event Action HideRequested;
        public event Action ReloadHeadlinesRequested;

        public SdoArea[] SdoAreas { get; set; }

        public enum AfterLoginAction
        {
            Start,
            StartWithoutDalamud,
            StartWithoutPlugins,
            StartWithoutThird,
            UpdateOnly,
            Repair,
            CancelLogin,
            ForceQR
        }

        public enum LoginCard
        {
            Logining = 0,
            MainPage = 1,
            ScanQrCode = 2,
            InjectMode = 3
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
            InjectModeSwitchCommand = new RelayCommand(SwitchMode);
            InjectGameCommand = new AsyncRelayCommand(TryInjectGameAsync, () => !IsInjecting);

            var frontierUrl = Updates.UpdateLease?.FrontierUrl;
#if DEBUG || RELEASENOUPDATE
            // FALLBACK
            frontierUrl ??= "https://launcher.finalfantasyxiv.com/v650/index.html?rc_lang={0}&time={1}";
#endif

            Launcher = App.GlobalSteamTicket == null
                ? new(App.Steam, App.UniqueIdCache, CommonSettings.Instance, frontierUrl)
                : new(App.GlobalSteamTicket, App.UniqueIdCache, CommonSettings.Instance, frontierUrl);

            // Login status check is disabled for CN; default to Online so the world status icon stays active
            WorldStatusColor = WorldStatusColorState.Online;
            IsInjectMode = false;
            FfxivProcessCollection = new ObservableCollection<FfxivProcess>();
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
            return !IsLoggingIn;
        }

        public void OnWindowClosed()
        {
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

        private bool _isLoggingIn;
        public bool IsLoggingIn
        {
            get => _isLoggingIn;
            set
            {
                if (SetProperty(ref _isLoggingIn, value))
                {
                    NotifyLoginCommandsCanExecuteChanged();
                }
            }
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

        private bool _isReadWegameInfo;
        public bool IsReadWegameInfo
        {
            get => _isReadWegameInfo;
            set => SetProperty(ref _isReadWegameInfo, value);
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
            set => SetProperty(ref _username, value);
        }

        private GuiLoginType _guiLoginType;
        public GuiLoginType GuiLoginType
        {
            get => _guiLoginType;
            set => SetProperty(ref _guiLoginType, value);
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
            set => SetProperty(ref _loginMessage, value);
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
