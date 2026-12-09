using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using CheapLoc;
using CommandLine;
using Config.Net;
using Newtonsoft.Json;
using Serilog;
using Serilog.Events;
using Velopack;
using XIVLauncher.Accounts;
using XIVLauncher.Common;
using XIVLauncher.Common.Dalamud;
using XIVLauncher.Common.Game;
using XIVLauncher.Common.Support;
using XIVLauncher.Common.Util;
using XIVLauncher.Common.Windows;
using XIVLauncher.PlatformAbstractions;
using XIVLauncher.Services;
using XIVLauncher.Services.Wpf;
using XIVLauncher.Settings;
using XIVLauncher.Settings.Parsers;
using XIVLauncher.Support;
using XIVLauncher.Windows;
using XIVLauncher.Xaml;

namespace XIVLauncher
{
    /// <summary>
    ///     Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        public class CmdLineOptions
        {
            [CommandLine.Option("dalamud-runner-override", Required = false, HelpText = "Path to a folder to override the dalamud runner with.")]
            public string RunnerOverride { get; set; }

            [CommandLine.Option("roamingPath", Required = false, HelpText = "Path to a folder to override the roaming path for XL with.")]
            public string RoamingPath { get; set; }

            [CommandLine.Option("noautologin", Required = false, HelpText = "Disable autologin.")]
            public bool NoAutoLogin { get; set; }

            [CommandLine.Option("gen-localizable", Required = false, HelpText = "Generate localizable files.")]
            public bool DoGenerateLocalizables { get; set; }

            [CommandLine.Option("gen-integrity", Required = false, HelpText = "Generate integrity files. Provide a game path.")]
            public string DoGenerateIntegrity { get; set; }

            [CommandLine.Option("account", Required = false, HelpText = "Account name to use.")]
            public string AccountName { get; set; }

            [CommandLine.Option("steamticket", Required = false, HelpText = "Steam ticket to use.")]
            public string SteamTicket { get; set; }

            [CommandLine.Option("clientlang", Required = false, HelpText = "Client language to use.")]
            public ClientLanguage? ClientLanguage { get; set; }

            // We don't care about these, just need it so that the parser doesn't error
            [CommandLine.Option("squirrel-updated", Hidden = true)]
            public string SquirrelUpdated { get; set; }

            [CommandLine.Option("squirrel-install", Hidden = true)]
            public string SquirrelInstall { get; set; }

            [CommandLine.Option("squirrel-obsolete", Hidden = true)]
            public string SquirrelObsolete { get; set; }

            [CommandLine.Option("squirrel-uninstall", Hidden = true)]
            public string SquirrelUninstall { get; set; }

            [CommandLine.Option("squirrel-firstrun", Hidden = true)]
            public bool SquirrelFirstRun { get; set; }

            [CommandLine.Option("inject", Hidden = true)]
            public bool InjectMode { get; set; }
        }

        public const string REPO_URL = LauncherAppState.REPO_URL;

        public static ILauncherSettingsV3 Settings
        {
            get => LauncherAppState.Settings;
            set => LauncherAppState.Settings = value;
        }

        public static WindowsSteam Steam
        {
            get => LauncherAppState.Steam;
            set => LauncherAppState.Steam = value;
        }

        public static CommonUniqueIdCache UniqueIdCache
        {
            get => LauncherAppState.UniqueIdCache;
            set => LauncherAppState.UniqueIdCache = value;
        }

        public static AccountManager AccountManager
        {
            get => LauncherAppState.AccountManager;
            set => LauncherAppState.AccountManager = value;
        }
#if !XL_NOAUTOUPDATE
        private UpdateLoadingDialog _updateWindow;
#endif

        public static CmdLineOptions CommandLine { get; private set; }

        private FileInfo _dalamudRunnerOverride = null;
        private MainWindow _mainWindow;
        private DalamudLoadingOverlay _dalamudOverlay;

        public static bool GlobalIsDisableAutologin
        {
            get => LauncherAppState.GlobalIsDisableAutologin;
            private set => LauncherAppState.GlobalIsDisableAutologin = value;
        }

        public static bool InjectMode { get; private set; }

        public static byte[] GlobalSteamTicket
        {
            get => LauncherAppState.GlobalSteamTicket;
            private set => LauncherAppState.GlobalSteamTicket = value;
        }

        public static DalamudUpdater DalamudUpdater
        {
            get => LauncherAppState.DalamudUpdater;
            private set => LauncherAppState.DalamudUpdater = value;
        }

        public App()
        {
#if !DEBUG
            try
            {
                AppDomain.CurrentDomain.UnhandledException += EarlyInitExceptionHandler;
                TaskScheduler.UnobservedTaskException += TaskSchedulerOnUnobservedTaskException;
            }
            catch
            {
                // ignored
            }
#endif
        }

        private static void OnSerilogLogLine(object sender, (string Line, LogEventLevel Level, DateTimeOffset TimeStamp, Exception Exception) e)
        {
            if (e.Exception == null)
                return;

            Troubleshooting.LogException(e.Exception, e.Line);
        }

        private void SetupSettings()
        {
            Settings = new ConfigurationBuilder<ILauncherSettingsV3>()
                       .UseCommandLineArgs()
                       .UseJsonFile(GetConfigPath("launcher"))
                       .UseTypeParser(new DirectoryInfoParser())
                       .UseTypeParser(new AddonListParser())
                       .UseTypeParser(new CommonJsonParser<PreserveWindowPosition.WindowPlacement>())
                       .Build();

            if (Settings.EnableVerboseLog.GetValueOrDefault(false)) {
                LogInit.LevelSwitch.MinimumLevel = LogEventLevel.Verbose;
            }
            Settings.EnableVerboseLog = false;
            Log.Information($"Current log level is {LogInit.LevelSwitch.MinimumLevel}");

            if (string.IsNullOrEmpty(Settings.AcceptLanguage))
            {
                Settings.AcceptLanguage = ApiHelpers.GenerateAcceptLanguage();
            }

            UniqueIdCache = new CommonUniqueIdCache(new FileInfo(Path.Combine(Paths.RoamingPath, "uidCache.json")));

            try
            {
                if (!string.IsNullOrEmpty(CommandLine.AccountName))
                {
                    App.Settings.CurrentAccountId = CommandLine.AccountName;
                    Log.Verbose("Account override: '{0}'", CommandLine.AccountName);
                }

                if (!string.IsNullOrEmpty(CommandLine.SteamTicket))
                {
                    GlobalSteamTicket = Convert.FromBase64String(CommandLine.SteamTicket);
                }

                if (CommandLine.ClientLanguage != null)
                {
                    App.Settings.Language = CommandLine.ClientLanguage;
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Could not apply settings overrides from command line");
            }
        }

        private void OnUpdateCheckFinished(bool finishUp)
        {
            AppServices.Dispatcher.Invoke(() =>
            {
                _useFullExceptionHandler = true;

#if !XL_NOAUTOUPDATE
                if (_updateWindow != null)
                    _updateWindow.Hide();
#endif

                if (!finishUp)
                    return;

                _mainWindow = new MainWindow();
                this.MainWindow = _mainWindow;
                this.ShutdownMode = ShutdownMode.OnMainWindowClose;
                _mainWindow.Closed += (_, _) => CloseDalamudOverlay();

#if !XL_NOAUTOUPDATE
                if (_updateWindow != null)
                {
                    _updateWindow.Close();
                    _updateWindow = null;
                }
#endif

                WpfServiceRegistry.SetMainWindowProvider(() => _mainWindow);
                _mainWindow.Initialize();

                try
                {
                    DalamudUpdater = new DalamudUpdater(new DirectoryInfo(Path.Combine(Paths.RoamingPath, "addon")),
                        new DirectoryInfo(Path.Combine(Paths.RoamingPath, "runtime")),
                        new DirectoryInfo(Path.Combine(Paths.RoamingPath, "dalamudAssets")),
                        new DirectoryInfo(Paths.RoamingPath),
                        UniqueIdCache,
                        Settings.DalamudRolloutBucket);

                    if (this._dalamudRunnerOverride != null)
                    {
                        DalamudUpdater.RunnerOverride = this._dalamudRunnerOverride;
                    }

                    Settings.DalamudRolloutBucket = DalamudUpdater.RolloutBucket;

                    _dalamudOverlay = new DalamudLoadingOverlay();
                    _dalamudOverlay.Hide();
                    DalamudUpdater.Overlay = _dalamudOverlay;

                    DalamudUpdater.Run(Updates.HaveFeatureFlag(Updates.LeaseFeatureFlags.ForceProxyDalamudAndAssets));
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Could not start dalamud updater");
                }
                if (InjectMode)
                {
                    _mainWindow.Model.InjectModeSwitchCommand.Execute(null);
                }
            });
        }

        private void CloseDalamudOverlay()
        {
            var overlay = _dalamudOverlay;
            _dalamudOverlay = null;

            if (overlay != null && !overlay.IsClosed)
            {
                overlay.Close();
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            CloseDalamudOverlay();
            base.OnExit(e);
        }

        private static void ShowDialogOrFallback(string text, string caption, DialogIcon icon = DialogIcon.None)
        {
            if (AppServices.IsInitialized)
            {
                try
                {
                    AppServices.Dialog.Show(
                        text,
                        caption,
                        DialogButtons.OK,
                        icon,
                        showHelpLinks: false,
                        showDiscordLink: false);
                    return;
                }
                catch
                {
                    // Fall back to native MessageBox if custom dialog cannot be shown during early boot
                }
            }

            var image = icon switch
            {
                DialogIcon.Error => MessageBoxImage.Error,
                DialogIcon.Warning => MessageBoxImage.Warning,
                DialogIcon.Information => MessageBoxImage.Information,
                DialogIcon.Question => MessageBoxImage.Question,
                _ => MessageBoxImage.None,
            };

            MessageBox.Show(text, caption, MessageBoxButton.OK, image);
        }

        private static void GenerateIntegrity(string path)
        {
            var result = IntegrityCheck.RunIntegrityCheckAsync(new DirectoryInfo(path), null).GetAwaiter().GetResult();
            string saveIntegrityPath = Path.Combine(Paths.RoamingPath, $"{result.GameVersion}.json");

            File.WriteAllText(saveIntegrityPath, JsonConvert.SerializeObject(result));

            ShowDialogOrFallback($"Successfully hashed {result.Hashes.Count} files to {path}.", "Hello Franz", DialogIcon.Information);
            Environment.Exit(0);
        }

        private static void GenerateLocalizables()
        {
            try
            {
                Loc.ExportLocalizable();
            }
            catch (Exception ex)
            {
                ShowDialogOrFallback(ex.ToString(), "XIVLauncherCN", DialogIcon.Error);
            }

            Environment.Exit(0);
        }

        private bool _useFullExceptionHandler = false;

        private void TaskSchedulerOnUnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
        {
            if (!e.Observed)
                EarlyInitExceptionHandler(sender, new UnhandledExceptionEventArgs(e.Exception, true));
        }

        private void EarlyInitExceptionHandler(object sender, UnhandledExceptionEventArgs e)
        {
            this.Dispatcher.Invoke(() =>
            {
                var exception = e.ExceptionObject as Exception;
                Log.Error(exception, "Unhandled exception");

                if (_useFullExceptionHandler && exception != null && AppServices.IsInitialized)
                {
                    try
                    {
                        DialogBuilder
                            .NewFrom(exception, "Unhandled", DialogExitOnCloseMode.ExitOnClose)
                            .WithAppendText("\n\nError during early initialization. Please report this error.\n\n" + e.ExceptionObject)
                            .Show();
                    }
                    catch
                    {
                        MessageBox.Show(
                            "Error during early initialization. Please report this error.\n\n" + e.ExceptionObject,
                            "XIVLauncher Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
                else
                {
                    ShowDialogOrFallback(
                        "Error during early initialization. Please report this error.\n\n" + e.ExceptionObject,
                        "XIVLauncher Error",
                        DialogIcon.Error);
                }

                Environment.Exit(-1);
            });
        }

        private static string GetConfigPath(string prefix) => Path.Combine(Paths.RoamingPath, $"{prefix}ConfigV3.json");

        public static void ResetConfig()
        {
            File.Delete(GetConfigPath("launcher"));
            Log.Information("Config file deleted.");
        }

        private void App_OnStartup(object sender, StartupEventArgs e)
        {
            WpfServiceRegistry.Initialize();

            // HW rendering commonly causes issues with material design, so we turn it off by default for now
            try
            {
                if (!EnvironmentSettings.IsHardwareRendered)
                    RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            }
            catch
            {
                // ignored
            }

            try
            {
                LogInit.Setup(
                    Path.Combine(Paths.RoamingPath, "output.log"),
                    Environment.GetCommandLineArgs());

                Log.Information("========================================================");
                Log.Information("Starting a session(v{Version} - {Hash})", AppUtil.GetAssemblyVersion(), AppUtil.GetGitHash());

                SerilogEventSink.Instance.LogLine += OnSerilogLogLine;
            }
            catch (Exception ex)
            {
                ShowDialogOrFallback("Could not set up logging. Please report this error.\n\n" + ex.Message, "XIVLauncherCN", DialogIcon.Error);
            }

            try
            {
                var helpWriter = new StringWriter();
                var parser = new Parser(config =>
                {
                    config.HelpWriter = helpWriter;
                    config.IgnoreUnknownArguments = true;
                });
                var result = parser.ParseArguments<CmdLineOptions>(Environment.GetCommandLineArgs());

                if (result.Errors.Any())
                {
                    ShowDialogOrFallback(helpWriter.ToString(), "Help", DialogIcon.None);
                }

                CommandLine = result.Value ?? new CmdLineOptions();

                if (!string.IsNullOrEmpty(CommandLine.RoamingPath))
                {
                    Paths.OverrideRoamingPath(CommandLine.RoamingPath);
                }

                if (!string.IsNullOrEmpty(CommandLine.RunnerOverride))
                {
                    this._dalamudRunnerOverride = new FileInfo(CommandLine.RunnerOverride);
                }

                if (CommandLine.NoAutoLogin)
                {
                    GlobalIsDisableAutologin = true;
                }

                if (!string.IsNullOrEmpty(CommandLine.DoGenerateIntegrity))
                {
                    GenerateIntegrity(CommandLine.DoGenerateIntegrity);
                }

                if (CommandLine.DoGenerateLocalizables)
                {
                    GenerateLocalizables();
                }
                if (CommandLine.InjectMode)
                {
                    InjectMode = true;
                }
            }
            catch (Exception ex)
            {
                ShowDialogOrFallback("Could not parse command line arguments. Please report this error.\n\n" + ex.Message, "XIVLauncherCN", DialogIcon.Error);
            }

            try
            {
                SetupSettings();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Settings were corrupted, resetting");
                File.Delete(GetConfigPath("launcher"));
                SetupSettings();
            }
            AccountManager = new AccountManager(Settings);
#if !XL_LOC_FORCEFALLBACKS
            try
            {
                if (App.Settings.LauncherLanguage == null)
                {
                    var currentUiLang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                    App.Settings.LauncherLanguage = App.Settings.LauncherLanguage.GetLangFromTwoLetterIso(currentUiLang);
                }

                Log.Information("Trying to set up Loc for language code {0}", App.Settings.LauncherLanguage.GetLocalizationCode());

                if (!App.Settings.LauncherLanguage.IsDefault())
                {
                    var locJson = AppUtil.GetFromResources($"XIVLauncher.Resources.Loc.xl.xl_{App.Settings.LauncherLanguage.GetLocalizationCode()}.json");
                    LauncherAppState.SetupLocalization(locJson);
                    Loc.Setup(locJson);
                }
                else
                {
                    LauncherAppState.SetupLocalizationWithFallbacks();
                    Loc.SetupWithFallbacks();
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Could not get language information. Setting up fallbacks.");
                LauncherAppState.SetupLocalization("{}");
                Loc.Setup("{}");
            }
#else
            // Force all fallbacks
            LauncherAppState.SetupLocalization("{}");
            Loc.Setup("{}");
#endif

            try
            {
                Steam = new WindowsSteam();

                if (Settings.AutoStartSteam.GetValueOrDefault(false))
                    Steam.KickoffAsyncStartup(Settings.IsFt.GetValueOrDefault(false) ? Constants.STEAM_FT_APP_ID : Constants.STEAM_APP_ID);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Could not set up Steam");
            }

            VelopackApp.Build().Run();
#if !XL_NOAUTOUPDATE
            if (!EnvironmentSettings.IsDisableUpdates)
            {
                try
                {
                    Log.Information("Starting update check...");

                    _updateWindow = new UpdateLoadingDialog();
                    _updateWindow.Show();

                    var updateMgr = new Updates();
                    updateMgr.OnUpdateCheckFinished += OnUpdateCheckFinished;

                    Task.Run(() => updateMgr.Run(EnvironmentSettings.IsPreRelease, AppServices.Changelog));
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Could not dispatch update check");

                    if (ex is HttpRequestException httpRequestException && httpRequestException.StatusCode.HasValue && (int)httpRequestException.StatusCode is 403 or 444 or 522)
                    {
                        ShowDialogOrFallback(
                            "错误: " + $"服务器返回了错误代码 {httpRequestException.StatusCode}.\n你的IP可能被WAF封禁, 请前往频道进行上报." + Environment.NewLine +
                            "XIVLauncher could not check for updates. Please check your internet connection or try again.\n\n" + ex,
                            "XIVLauncher Error",
                            DialogIcon.Error);
                    }
                    else
                    {
                        ShowDialogOrFallback(
                            "错误: " + ex.Message + Environment.NewLine +
                            "XIVLauncher could not check for updates. Please check your internet connection or try again.\n\n" + ex,
                            "XIVLauncher Error",
                            DialogIcon.Error);
                    }

                    Environment.Exit(0);
                    return;
                }
            }
#endif

            try
            {
                if (App.Settings.LauncherLanguage == LauncherLanguage.Russian &&
                    this.Resources["UaBrush"] is Brush uaBrush)
                {
                    this.Resources["PrimaryHueLightBrush"] = uaBrush;
                    this.Resources["PrimaryHueMidBrush"] = uaBrush;
                    this.Resources["PrimaryHueDarkBrush"] = uaBrush;
                }
            }
            catch
            {
                // ignored
            }

            if (EnvironmentSettings.IsDisableUpdates)
            {
                OnUpdateCheckFinished(true);
                return;
            }

#if XL_NOAUTOUPDATE
            OnUpdateCheckFinished(true);
#endif
        }
    }
}
