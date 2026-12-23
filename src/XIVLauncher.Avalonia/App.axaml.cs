#nullable enable

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using CheapLoc;
using Material.Colors;
using Material.Styles.Themes;
using Serilog;
using Serilog.Events;
using Velopack;
using XIVLauncher.Accounts;
using XIVLauncher.Avalonia.Services;
using XIVLauncher.Avalonia.Views;
using XIVLauncher.Common;
using XIVLauncher.Common.Dalamud;
using XIVLauncher.Common.Game;
using XIVLauncher.Common.PlatformAbstractions;
using XIVLauncher.Common.Serialization;
using XIVLauncher.Common.Support;
using XIVLauncher.Common.Util;
using XIVLauncher.PlatformAbstractions;
using XIVLauncher.Services;
using XIVLauncher.Settings;
using XIVLauncher.Support;
using XIVLauncher.Xaml;

namespace XIVLauncher.Avalonia
{
    public partial class App : Application
    {
        public class CmdLineOptions
        {
            public string? RunnerOverride { get; set; }
            public string? RoamingPath { get; set; }
            public bool NoAutoLogin { get; set; }
            public bool DoGenerateLocalizables { get; set; }
            public string? DoGenerateIntegrity { get; set; }
            public string? AccountName { get; set; }
            public string? SteamTicket { get; set; }
            public ClientLanguage? ClientLanguage { get; set; }
            public bool SoftwareRender { get; set; }
            public string? SquirrelUpdated { get; set; }
            public string? SquirrelInstall { get; set; }
            public string? SquirrelObsolete { get; set; }
            public string? SquirrelUninstall { get; set; }
            public bool SquirrelFirstRun { get; set; }
            public bool InjectMode { get; set; }

            public static CmdLineOptions Parse(string[] args)
            {
                var options = new CmdLineOptions();
                if (args == null || args.Length == 0)
                    return options;

                for (var i = 0; i < args.Length; i++)
                {
                    var arg = args[i];
                    if (string.IsNullOrEmpty(arg) || !arg.StartsWith("--", StringComparison.Ordinal))
                        continue;

                    string name;
                    string? inlineValue = null;
                    var eqIndex = arg.IndexOf('=', 2);
                    if (eqIndex > 2)
                    {
                        name = arg.Substring(2, eqIndex - 2);
                        inlineValue = arg.Substring(eqIndex + 1);
                    }
                    else
                    {
                        name = arg.Substring(2);
                    }

                    string? ReadNextValue()
                    {
                        if (inlineValue != null)
                            return inlineValue;
                        if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                            return args[++i];
                        return null;
                    }

                    bool ReadBoolFlag()
                    {
                        if (inlineValue == null)
                            return true;
                        return !bool.TryParse(inlineValue, out var parsed) || parsed;
                    }

                    switch (name.ToLowerInvariant())
                    {
                        case "dalamud-runner-override":
                            options.RunnerOverride = ReadNextValue();
                            break;
                        case "roamingpath":
                            options.RoamingPath = ReadNextValue();
                            break;
                        case "noautologin":
                            options.NoAutoLogin = ReadBoolFlag();
                            break;
                        case "gen-localizable":
                            options.DoGenerateLocalizables = ReadBoolFlag();
                            break;
                        case "gen-integrity":
                            options.DoGenerateIntegrity = ReadNextValue();
                            break;
                        case "account":
                            options.AccountName = ReadNextValue();
                            break;
                        case "steamticket":
                            options.SteamTicket = ReadNextValue();
                            break;
                        case "clientlang":
                            options.ClientLanguage = ParseClientLanguage(ReadNextValue());
                            break;
                        case "software-render":
                            options.SoftwareRender = ReadBoolFlag();
                            break;
                        case "squirrel-updated":
                            options.SquirrelUpdated = ReadNextValue();
                            break;
                        case "squirrel-install":
                            options.SquirrelInstall = ReadNextValue();
                            break;
                        case "squirrel-obsolete":
                            options.SquirrelObsolete = ReadNextValue();
                            break;
                        case "squirrel-uninstall":
                            options.SquirrelUninstall = ReadNextValue();
                            break;
                        case "squirrel-firstrun":
                            options.SquirrelFirstRun = ReadBoolFlag();
                            break;
                        case "inject":
                            options.InjectMode = ReadBoolFlag();
                            break;
                    }
                }

                return options;
            }

            private static ClientLanguage? ParseClientLanguage(string? value)
            {
                if (string.IsNullOrWhiteSpace(value))
                    return null;

                return value.Trim().ToLowerInvariant() switch
                {
                    "japanese" or "0" => global::XIVLauncher.Common.ClientLanguage.Japanese,
                    "english" or "1" => global::XIVLauncher.Common.ClientLanguage.English,
                    "german" or "2" => global::XIVLauncher.Common.ClientLanguage.German,
                    "french" or "3" => global::XIVLauncher.Common.ClientLanguage.French,
                    "chinesesimplified" or "4" => global::XIVLauncher.Common.ClientLanguage.ChineseSimplified,
                    _ => null,
                };
            }
        }

        public const string REPO_URL = LauncherAppState.REPO_URL;

        public static ILauncherSettingsV3? Settings
        {
            get => LauncherAppState.Settings;
            set => LauncherAppState.Settings = value;
        }

        public static ISteam? Steam
        {
            get => LauncherAppState.Steam;
            set => LauncherAppState.Steam = value;
        }

        public static CommonUniqueIdCache? UniqueIdCache
        {
            get => LauncherAppState.UniqueIdCache;
            set => LauncherAppState.UniqueIdCache = value;
        }

        public static AccountManager? AccountManager
        {
            get => LauncherAppState.AccountManager;
            set => LauncherAppState.AccountManager = value;
        }

        public static CmdLineOptions CommandLine { get; private set; } = new();

        public static bool GlobalIsDisableAutologin
        {
            get => LauncherAppState.GlobalIsDisableAutologin;
            private set => LauncherAppState.GlobalIsDisableAutologin = value;
        }

        public static bool InjectMode { get; private set; }

        public static byte[]? GlobalSteamTicket
        {
            get => LauncherAppState.GlobalSteamTicket;
            private set => LauncherAppState.GlobalSteamTicket = value;
        }

        public static DalamudUpdater? DalamudUpdater
        {
            get => LauncherAppState.DalamudUpdater;
            private set => LauncherAppState.DalamudUpdater = value;
        }

#if !XL_NOAUTOUPDATE
        private UpdateLoadingDialog? _updateWindow;
#endif
        private IClassicDesktopStyleApplicationLifetime? _desktopLifetime;
        private FileInfo? _dalamudRunnerOverride;
        private MainWindow? _mainWindow;
        private DalamudLoadingOverlayWindow? _dalamudOverlay;
        private bool _useFullExceptionHandler;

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

        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);

            // Ensure primary/secondary blue buttons & FABs use crisp White foregrounds
            // (matching WPF MaterialDesignThemes instead of Material.Avalonia's dark Blue-500 contrast default).
            var materialTheme = Styles.OfType<MaterialTheme>().FirstOrDefault();
            if (materialTheme != null)
            {
                // Force MaterialThemeBase.OnResourcedAccessed() to initialize InternalResources and
                // _currentTheme from XAML properties before overriding ForegroundColor to White.
                ((IResourceNode)materialTheme).TryGetResource("MaterialPrimaryMidBrush", ThemeVariant.Dark, out _);

                var current = materialTheme.CurrentTheme;
                var theme = Theme.Create(Theme.Dark, current.PrimaryMid.Color, current.SecondaryMid.Color);
                theme.PrimaryLight = new ColorPair(current.PrimaryLight.Color, Colors.White);
                theme.PrimaryMid = new ColorPair(current.PrimaryMid.Color, Colors.White);
                theme.PrimaryDark = new ColorPair(current.PrimaryDark.Color, Colors.White);
                theme.SecondaryLight = new ColorPair(current.SecondaryLight.Color, Colors.White);
                theme.SecondaryMid = new ColorPair(current.SecondaryMid.Color, Colors.White);
                theme.SecondaryDark = new ColorPair(current.SecondaryDark.Color, Colors.White);
                materialTheme.CurrentTheme = theme;
            }
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                _desktopLifetime = desktop;
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                desktop.ShutdownRequested += (_, _) => CloseDalamudOverlay();

                Startup(desktop, desktop.Args ?? Array.Empty<string>());
            }

            base.OnFrameworkInitializationCompleted();
        }

        private void Startup(IClassicDesktopStyleApplicationLifetime desktop, string[] args)
        {
            AvaloniaServiceRegistry.Initialize(desktop);

            try
            {
                LogInit.Setup(
                    Path.Combine(Paths.RoamingPath, "output.log"),
                    Environment.GetCommandLineArgs());

                Log.Information("========================================================");
                Log.Information("Starting an Avalonia session(v{Version} - {Hash})", AppUtil.GetAssemblyVersion(), AppUtil.GetGitHash());

                SerilogEventSink.Instance.LogLine += OnSerilogLogLine;
            }
            catch (Exception ex)
            {
                ShowDialogOrFallback("Could not set up logging. Please report this error.\n\n" + ex.Message, "XIVLauncherCN", DialogIcon.Error);
            }

            try
            {
                CommandLine = CmdLineOptions.Parse(Environment.GetCommandLineArgs());

                if (!string.IsNullOrEmpty(CommandLine.RoamingPath))
                {
                    Paths.OverrideRoamingPath(CommandLine.RoamingPath);
                }

                if (!string.IsNullOrEmpty(CommandLine.RunnerOverride))
                {
                    _dalamudRunnerOverride = new FileInfo(CommandLine.RunnerOverride);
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
                var configPath = GetConfigPath("launcher");
                if (File.Exists(configPath))
                    File.Delete(configPath);
                SetupSettings();
            }

            AccountManager = new AccountManager(Settings!);

#if !XL_LOC_FORCEFALLBACKS
            try
            {
                if (Settings != null)
                {
                    if (Settings.LauncherLanguage == null)
                    {
                        var currentUiLang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                        Settings.LauncherLanguage = Settings.LauncherLanguage.GetLangFromTwoLetterIso(currentUiLang);
                    }

                    Log.Information("Trying to set up Loc for language code {0}", Settings.LauncherLanguage.GetLocalizationCode());

                    if (!Settings.LauncherLanguage.IsDefault())
                    {
                        var locJson = AppUtil.GetFromResources($"XIVLauncher.Resources.Loc.xl.xl_{Settings.LauncherLanguage.GetLocalizationCode()}.json");
                        LauncherAppState.SetupLocalization(locJson);
                        Loc.Setup(locJson);
                    }
                    else
                    {
                        LauncherAppState.SetupLocalizationWithFallbacks();
                        Loc.SetupWithFallbacks();
                    }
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
            LauncherAppState.SetupLocalization("{}");
            Loc.Setup("{}");
#endif

            try
            {
                Steam = AppServices.Platform.CreateSteam();

                if (Steam != null && Settings != null && Settings.AutoStartSteam.GetValueOrDefault(false))
                    Steam.KickoffAsyncStartup(Settings.IsFt.GetValueOrDefault(false) ? Constants.STEAM_FT_APP_ID : Constants.STEAM_APP_ID);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Could not set up Steam");
            }

            // The Velopack feed and installer currently ship Windows binaries only.
            if (OperatingSystem.IsWindows())
                VelopackApp.Build().Run();

#if !XL_NOAUTOUPDATE
            if (OperatingSystem.IsWindows() && !EnvironmentSettings.IsDisableUpdates)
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
                if (Settings?.LauncherLanguage == LauncherLanguage.Russian &&
                    Resources.TryGetResource("UaBrush", ActualThemeVariant, out var uaBrushObj) &&
                    uaBrushObj is IBrush uaBrush)
                {
                    Resources["PrimaryHueLightBrush"] = uaBrush;
                    Resources["PrimaryHueMidBrush"] = uaBrush;
                    Resources["PrimaryHueDarkBrush"] = uaBrush;
                }
            }
            catch
            {
                // ignored
            }

#if !WINDOWS && !XL_NOAUTOUPDATE
            if (!EnvironmentSettings.IsDisableUpdates && !string.IsNullOrEmpty(AppUtil.UnixReleaseTag))
            {
                _ = UpdateUnixLauncherAsync(args);
                return;
            }
#endif
            if (!OperatingSystem.IsWindows() || EnvironmentSettings.IsDisableUpdates)
            {
                OnUpdateCheckFinished(true);
                return;
            }

#if XL_NOAUTOUPDATE
            OnUpdateCheckFinished(true);
#endif
        }

#if !WINDOWS && !XL_NOAUTOUPDATE
        private async Task UpdateUnixLauncherAsync(string[] args)
        {
            var restarted = false;
            using var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(10));
            try
            {
                _updateWindow = new UpdateLoadingDialog();
                _updateWindow.SkipUpdateButton.IsVisible = true;
                _updateWindow.SkipUpdateButton.Click += (_, _) => timeout.Cancel();
                _updateWindow.Closed += (_, _) => timeout.Cancel();
                _updateWindow.Show();
                var model = (XIVLauncher.Windows.ViewModel.UpdateLoadingDialogViewModel)_updateWindow.DataContext!;
                var preview = EnvironmentSettings.IsPreRelease || string.Equals(Settings?.UpdateChannel, "beta", StringComparison.OrdinalIgnoreCase);
                restarted = await Common.Unix.UnixLauncherUpdater.RunAsync(AppUtil.UnixReleaseTag, preview, args,
                    message => AppServices.Dispatcher.Post(() => model.UpdateCheckLoc = message), timeout.Token);
            }
            catch (OperationCanceledException)
            {
                Log.Information("Launcher update skipped or timed out");
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Launcher update failed, continuing with the installed version");
            }

            if (restarted)
                AppServices.Lifetime.Exit();
            else
                OnUpdateCheckFinished(true);
        }
#endif

        private static void OnSerilogLogLine(object? sender, (string Line, LogEventLevel Level, DateTimeOffset TimeStamp, Exception? Exception) e)
        {
            if (e.Exception == null)
                return;

            Troubleshooting.LogException(e.Exception, e.Line);
        }

        private void SetupSettings()
        {
            Settings = new JsonLauncherSettingsV3(GetConfigPath("launcher"));

            if (Settings.EnableVerboseLog.GetValueOrDefault(false))
            {
                LogInit.LevelSwitch.MinimumLevel = LogEventLevel.Verbose;
            }

            Settings.EnableVerboseLog = false;
            Log.Information("Current log level is {Level}", LogInit.LevelSwitch.MinimumLevel);

            if (string.IsNullOrEmpty(Settings.AcceptLanguage))
            {
                Settings.AcceptLanguage = ApiHelpers.GenerateAcceptLanguage();
            }

            UniqueIdCache = new CommonUniqueIdCache(new FileInfo(Path.Combine(Paths.RoamingPath, "uidCache.json")));

            try
            {
                if (!string.IsNullOrEmpty(CommandLine.AccountName))
                {
                    Settings.CurrentAccountId = CommandLine.AccountName;
                    Log.Verbose("Account override: '{0}'", CommandLine.AccountName);
                }

                if (!string.IsNullOrEmpty(CommandLine.SteamTicket))
                {
                    GlobalSteamTicket = Convert.FromBase64String(CommandLine.SteamTicket);
                }

                if (CommandLine.ClientLanguage != null)
                {
                    Settings.Language = CommandLine.ClientLanguage;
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
                if (_desktopLifetime != null)
                {
                    _desktopLifetime.MainWindow = _mainWindow;
                    _desktopLifetime.ShutdownMode = ShutdownMode.OnMainWindowClose;
                }

                _mainWindow.Closed += (_, _) => CloseDalamudOverlay();

#if !XL_NOAUTOUPDATE
                if (_updateWindow != null)
                {
                    _updateWindow.Close();
                    _updateWindow = null;
                }
#endif

                AvaloniaServiceRegistry.SetMainWindowProvider(() => _mainWindow);
                _mainWindow.Initialize(InjectMode);

                try
                {
                    DalamudUpdater = new DalamudUpdater(
                        new DirectoryInfo(Path.Combine(Paths.RoamingPath, "addon")),
                        new DirectoryInfo(Path.Combine(Paths.RoamingPath, "runtime")),
                        new DirectoryInfo(Path.Combine(Paths.RoamingPath, "dalamudAssets")),
                        new DirectoryInfo(Paths.RoamingPath),
                        UniqueIdCache,
                        Settings?.DalamudRolloutBucket);

                    if (_dalamudRunnerOverride != null)
                    {
                        DalamudUpdater.RunnerOverride = _dalamudRunnerOverride;
                    }

                    if (Settings != null)
                    {
                        Settings.DalamudRolloutBucket = DalamudUpdater.RolloutBucket;
                    }

                    _dalamudOverlay = new DalamudLoadingOverlayWindow();
                    _dalamudOverlay.Hide();
                    DalamudUpdater.Overlay = _dalamudOverlay;

                    DalamudUpdater.Run(Updates.HaveFeatureFlag(Updates.LeaseFeatureFlags.ForceProxyDalamudAndAssets));
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Could not start dalamud updater");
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
                    // Fall through to log if Avalonia window cannot be shown during early boot
                }
            }

            Log.Error("[{Caption}] {Text}", caption, text);
        }

        private static void GenerateIntegrity(string path)
        {
            var result = IntegrityCheck.RunIntegrityCheckAsync(new DirectoryInfo(path), null).GetAwaiter().GetResult();
            var saveIntegrityPath = Path.Combine(Paths.RoamingPath, $"{result.GameVersion}.json");

            File.WriteAllText(saveIntegrityPath, System.Text.Json.JsonSerializer.Serialize(result, CommonJsonContext.Default.IntegrityCheckResult));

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

        private void TaskSchedulerOnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            if (!e.Observed)
                EarlyInitExceptionHandler(sender, new UnhandledExceptionEventArgs(e.Exception, true));
        }

        private void EarlyInitExceptionHandler(object? sender, UnhandledExceptionEventArgs e)
        {
            void HandleException()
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
                        Log.Fatal(exception, "Failed to display unhandled exception dialog");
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
            }

            if (AppServices.IsInitialized)
            {
                AppServices.Dispatcher.Invoke(HandleException);
            }
            else
            {
                HandleException();
            }
        }

        private static string GetConfigPath(string prefix) => Path.Combine(Paths.RoamingPath, $"{prefix}ConfigV3.json");

        public static void ResetConfig()
        {
            var configPath = GetConfigPath("launcher");
            if (File.Exists(configPath))
                File.Delete(configPath);
            Log.Information("Config file deleted.");
        }
    }
}
