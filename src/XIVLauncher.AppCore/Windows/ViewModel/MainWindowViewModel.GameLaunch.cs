using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheapLoc;
using Serilog;
using XIVLauncher.Common;
using XIVLauncher.Common.Addon;
using XIVLauncher.Common.Dalamud;
using XIVLauncher.Common.Game;
using XIVLauncher.Common.Game.Exceptions;
using XIVLauncher.Common.Game.Patch;
using XIVLauncher.Common.Game.Patch.Acquisition;
using XIVLauncher.Common.Game.Patch.PatchList;
using XIVLauncher.Common.PlatformAbstractions;
using XIVLauncher.Common.Util;
using XIVLauncher.Game;
using XIVLauncher.PlatformAbstractions;
using XIVLauncher.Services;
using XIVLauncher.Support;

namespace XIVLauncher.Windows.ViewModel
{
    public partial class MainWindowViewModel
    {
        private async Task<bool> TryProcessLoginResult(Launcher.LoginResult loginResult, bool isSteam, AfterLoginAction action)
        {
            if (loginResult.State == Launcher.LoginState.NoService)
            {
                _dialogService.Show(
                    Loc.Localize("LoginNoServiceMessage",
                        "This account isn't eligible to play the game. Please make sure that you have an active subscription and that it is paid up.\n\nIf you bought the game on Steam, make sure to check the \"Use Steam service account\" checkbox while logging in.\nIf Auto-Login is enabled, hold shift while starting to access settings."),
                    "Error",
                    DialogButtons.OK, DialogIcon.Error, showHelpLinks: false, showDiscordLink: false);

                return false;
            }

            if (loginResult.State == Launcher.LoginState.NoTerms)
            {
                _dialogService.Show(
                    Loc.Localize("LoginAcceptTermsMessage",
                        "Please accept the Terms of Use in the official launcher."),
                    "Error", DialogButtons.OK, DialogIcon.Error, showOfficialLauncher: true);

                return false;
            }

            if (ShowBootPatchErrorIfNeeded(loginResult))
                return false;

            if (loginResult.State == Launcher.LoginState.NeedsPatchGame)
            {
                if (_settings.AskBeforePatchInstall ?? true)
                {
                    var selfPatchAsk = _dialogService.Show(
                        Loc.Localize("PatchInstallDisclaimer",
                            "A new patch has been found that needs to be installed before you can play.\nDo you wish for XIVLauncher to install it?"),
                        "Out of date", DialogButtons.YesNo, DialogIcon.Information);

                    if (selfPatchAsk == DialogResult.No)
                        return false;
                }

                if (!await InstallGamePatch(loginResult).ConfigureAwait(false))
                {
                    Log.Error("patchSuccess != true");
                    return false;
                }

                loginResult.State = Launcher.LoginState.Ok;
            }

            if (action == AfterLoginAction.UpdateOnly)
            {
                _dialogService.Show(
                    Loc.Localize("LoginNoStartOk",
                        "An update check was executed and any pending updates were installed."), "XIVLauncherCN",
                    DialogButtons.OK, DialogIcon.Information, showHelpLinks: false, showDiscordLink: false);

                return false;
            }

            if (loginResult.State == Launcher.LoginState.NeedRetry)
            {
                Log.Error("loginResult.State == NeedRetry");
                _dialogService.Show(
                    Loc.Localize("LoginNeedRetry",
                                 "登录失败,建议尝试重新扫码登录."), "XIVLauncherCN",
                    DialogButtons.OK, DialogIcon.Information, showHelpLinks: false, showDiscordLink: false);
                return false;
            }

            if (_dialogService.AssertOrShowError(loginResult.State == Launcher.LoginState.Ok, "TryProcessLoginResult: loginResult.State should have been Launcher.LoginState.Ok"))
                return false;

#if !DEBUG
            //if (!await CheckGateStatus().ConfigureAwait(false))
            //    return false;
#endif

            HideRequested?.Invoke();

            while (true)
            {
                List<Exception> exceptions = new();

                try
                {
                    if (loginResult.OauthLogin == null)
                    {
                        Log.Error("OauthLogin 为空，无法启动游戏");
                        _dialogService.Show("登录会话已过期或无效，请重新登录。", "XIVLauncherCN", DialogButtons.OK, DialogIcon.Information);
                        return false;
                    }

                    if (string.IsNullOrEmpty(loginResult.OauthLogin.SessionId) || string.IsNullOrEmpty(loginResult.OauthLogin.SndaId))
                    {
                        Log.Error("SID或SNDAID为空，取消登录");
                        _dialogService.Show("SID或SNDAID为空", "Error", DialogButtons.OK, DialogIcon.Error, showOfficialLauncher: true);
                        return false;
                    }

                    using var process = await StartGameAndAddon(
                        loginResult,
                        isSteam,
                        action == AfterLoginAction.StartWithoutDalamud || Updates.HaveFeatureFlag(Updates.LeaseFeatureFlags.GlobalDisableDalamud),
                        action == AfterLoginAction.StartWithoutThird,
                        action == AfterLoginAction.StartWithoutPlugins).ConfigureAwait(false);

                    if (process == null)
                        return false;

                    if (_settings.TreatNonZeroExitCodeAsFailure == true && GetGameExitCode(process) is int exitCode && exitCode != 0)
                    {
                        switch (new DialogBuilder()
                                .WithTextFormatted(
                                    Loc.Localize("LaunchGameNonZeroExitCode",
                                        "It looks like the game has exited with a fatal error. Do you want to relaunch the game?\n\nExit code: 0x{0:X8}"),
                                    (uint)exitCode)
                                .WithIcon(DialogIcon.Warning)
                                .WithShowHelpLinks(true)
                                .WithShowDiscordLink(true)
                                .WithShowNewGitHubIssue(true)
                                .WithButtons(DialogButtons.YesNoCancel)
                                .WithDefaultResult(DialogResult.Yes)
                                .WithCancelResult(DialogResult.No)
                                .WithYesButtonText(Loc.Localize("LaunchGameRelaunch", "_Relaunch"))
                                .WithNoButtonText(Loc.Localize("LaunchGameClose", "_Close"))
                                .WithCancelButtonText(Loc.Localize("LaunchGameDoNotAskAgain", "_Don't ask again"))
                                .Show(_dialogService))
                        {
                            case DialogResult.Yes:
                                continue;

                            case DialogResult.No:
                                return true;

                            case DialogResult.Cancel:
                                _settings.TreatNonZeroExitCodeAsFailure = false;
                                return true;
                        }
                    }

                    return true;
                }
                catch (AggregateException ex)
                {
                    Log.Error(ex, "StartGameAndError resulted in one or more exceptions.");

                    exceptions.Add(ex.Flatten().InnerException);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "StartGameAndError resulted in an exception.");

                    exceptions.Add(ex);
                }

                var builder = new DialogBuilder()
                              .WithIcon(DialogIcon.Error)
                              .WithShowHelpLinks(true)
                              .WithShowDiscordLink(true)
                              .WithShowNewGitHubIssue(true)
                              .WithButtons(DialogButtons.YesNo)
                              .WithDefaultResult(DialogResult.No)
                              .WithCancelResult(DialogResult.No)
                              .WithYesButtonText(Loc.Localize("LaunchGameRetry", "_Try again"))
                              .WithNoButtonText(Loc.Localize("LaunchGameClose", "_Close"));

                //NOTE(goat): This HAS to handle all possible exceptions from StartGameAndAddon!!!!!
                List<string> summaries = new();
                List<string> actionables = new();
                List<string> descriptions = new();

                foreach (var exception in exceptions)
                {
                    switch (exception)
                    {
                        case DalamudRunnerException:
                        case GameExitedException:
                            var count = 0;

                            foreach (var processName in new string[] { "ffxiv_dx11", "ffxiv" })
                            {
                                foreach (var process in Process.GetProcessesByName(processName))
                                {
                                    count++;
                                    process.Dispose();
                                }
                            }

                            if (count >= 2)
                            {
                                summaries.Add(Loc.Localize("MultiboxDeniedWarningSummary",
                                    "You can't launch more than two instances of the game by default."));
                                actionables.Add(string.Format(
                                    Loc.Localize("MultiboxDeniedWarningActionable",
                                        "Please check if there is an instance of the game that did not close correctly. (Detected: {0})"),
                                    count));
                                descriptions.Add(null);

                                builder.WithButtons(DialogButtons.YesNoCancel)
                                       .WithDefaultResult(DialogResult.Yes)
                                       .WithCancelButtonText(Loc.Localize("LaunchGameKillThenRetry", "_Kill then try again"));
                            }
                            else
                            {
                                summaries.Add(Loc.Localize("GameExitedPrematurelyErrorSummary",
                                    "XIVLauncher could not start the game correctly."));
                                descriptions.Add(null);

                                var actionableText = Loc.Localize("GameExitedPrematurelyErrorActionable",
                                    "This may be a temporary issue. Please try restarting your PC.\nIt is possible that your game installation is not valid - choose \"Repair game files\" in XIVLauncher.");
                                actionableText += Loc.Localize("GameExitedPrematurelyErrorAV",
                                    "\nThis issue could also be caused by your Antivirus program mistakenly marking XIVLauncher as malicious. You may have to add exclusions to its settings - please check our FAQ for more information.");

                                actionables.Add(actionableText);
                            }

                            builder.WithShowNewGitHubIssue(false);

                            break;

                        case BinaryNotPresentException:
                            summaries.Add(Loc.Localize("BinaryNotPresentErrorSummary",
                                "Could not find the game executable."));
                            actionables.Add(Loc.Localize("BinaryNotPresentErrorActionable",
                                "This might be caused by your antivirus. You may have to reinstall the game."));
                            descriptions.Add(null);
                            break;

                        case IOException:
                            summaries.Add(Loc.Localize("LoginIoErrorSummary",
                                "Could not locate game data files."));
                            summaries.Add(Loc.Localize("LoginIoErrorActionable",
                                "This may mean that the game path set in XIVLauncher isn't preset, e.g. on a disconnected drive or network storage. Please check the game path in the XIVLauncher settings."));
                            descriptions.Add(exception.ToString());
                            break;

                        case Win32Exception win32Exception:
                            summaries.Add(string.Format(
                                Loc.Localize("UnexpectedErrorSummary",
                                    "Unexpected error has occurred. ({0})"),
                                $"0x{(uint)win32Exception.HResult:X8}: {win32Exception.Message}"));
                            actionables.Add(Loc.Localize("UnexpectedErrorActionable",
                                "Please report this error."));
                            descriptions.Add(exception.ToString());
                            break;

                        default:
                            summaries.Add(string.Format(
                                Loc.Localize("UnexpectedErrorSummary",
                                    "Unexpected error has occurred. ({0})"),
                                exception.Message));
                            actionables.Add(Loc.Localize("UnexpectedErrorActionable",
                                "Please report this error."));
                            descriptions.Add(exception.ToString());
                            break;
                    }
                }

                if (exceptions.Count == 1)
                {
                    builder.WithText($"{summaries[0]}\n\n{actionables[0]}")
                           .WithDescription(descriptions[0]);
                }
                else
                {
                    builder.WithText(Loc.Localize("MultipleErrors", "Multiple errors have occurred."));

                    for (var i = 0; i < summaries.Count; i++)
                    {
                        builder.WithAppendText($"\n{i + 1}. {summaries[i]}\n    => {actionables[i]}");
                        if (string.IsNullOrWhiteSpace(descriptions[i]))
                            continue;
                        builder.WithAppendDescription($"########## Exception {i + 1} ##########\n{descriptions[i]}\n\n");
                    }
                }

                if (descriptions.Any(x => x != null))
                    builder.WithAppendSettingsDescription("Login");

                switch (builder.Show(_dialogService))
                {
                    case DialogResult.Yes:
                        continue;

                    case DialogResult.No:
                        return false;

                    case DialogResult.Cancel:
                        for (var pass = 0; pass < 8; pass++)
                        {
                            var allKilled = true;

                            foreach (var processName in new string[] { "ffxiv_dx11", "ffxiv" })
                            {
                                foreach (var process in Process.GetProcessesByName(processName))
                                {
                                    allKilled = false;

                                    try
                                    {
                                        process.Kill();
                                    }
                                    catch (Exception ex2)
                                    {
                                        Log.Warning(ex2, "Could not kill process (PID={0}, name={1})", process.Id, process.ProcessName);
                                    }
                                    finally
                                    {
                                        process.Dispose();
                                    }
                                }
                            }

                            if (allKilled)
                                break;
                        }

                        await Task.Delay(1000).ConfigureAwait(false);
                        continue;
                }
            }
        }

        private static int? GetGameExitCode(Process process)
        {
            try
            {
                return process.ExitCode;
            }
            catch (InvalidOperationException) when (!OperatingSystem.IsWindows())
            {
                // Unix cannot report the exit code of a Wine client attached by PID.
                return null;
            }
        }

        public async Task<Process> StartGameAndAddon(Launcher.LoginResult loginResult, bool isSteam, bool forceNoDalamud, bool noThird, bool noPlugins)
        {
            var stopwatch = new Stopwatch();
            stopwatch.Start();
            var dalamudLauncher = new DalamudLauncher(AppServices.Platform.CreateDalamudRunner(), LauncherAppState.DalamudUpdater, _settings.InGameAddonLoadMethod.GetValueOrDefault(DalamudLoadMethod.DllInject),
                _settings.GamePath,
                new DirectoryInfo(Paths.RoamingPath),
                new DirectoryInfo(Paths.RoamingPath),
                _settings.Language.GetValueOrDefault(ClientLanguage.English),
                (int)_settings.DalamudInjectionDelayMs,
                false,
                noPlugins,
                noThird,
                await Troubleshooting.GetTroubleshootingJsonAsync().ConfigureAwait(false));

            var dalamudOk = false;

            var dalamudCompatCheck = AppServices.Platform.CreateDalamudCompatibilityCheck();

            try
            {
                dalamudCompatCheck?.EnsureCompatibility();
            }
            catch (IDalamudCompatibilityCheck.NoRedistsException ex)
            {
                Log.Error(ex, "No Dalamud Redists found");

                _dialogService.Show(
                    Loc.Localize("DalamudVc2019RedistError",
                        "The XIVLauncher in-game addon needs the Microsoft Visual C++ 2015-2019 redistributable to be installed to continue. Please install it from the Microsoft homepage."),
                    "XIVLauncherCN", DialogButtons.OK, DialogIcon.Warning);
            }
            catch (IDalamudCompatibilityCheck.ArchitectureNotSupportedException ex)
            {
                Log.Error(ex, "Architecture not supported");

                _dialogService.Show(
                    Loc.Localize("DalamudArchError",
                        "Dalamud cannot run your computer's architecture. Please make sure that you are running a 64-bit version of Windows.\nIf you are using Windows on ARM, please make sure that x64-Emulation is enabled for XIVLauncher."),
                    "XIVLauncherCN", DialogButtons.OK, DialogIcon.Warning);
            }

            if (_settings.InGameAddonEnabled && !forceNoDalamud)
            {
                try
                {
                    var dalamudStatus = await Task.Run(() => dalamudLauncher.HoldForUpdate(_settings.GamePath)).ConfigureAwait(false);
                    dalamudOk = dalamudStatus == DalamudLauncher.DalamudInstallState.Ok;
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Couldn't DalamudLauncher::HoldForUpdate()");

                    var ensurementErrorMessage = Loc.Localize("DalamudEnsurementError",
                                                              "Could not download necessary data files to use Dalamud and plugins.\nThis could be a problem with your internet connection, or might be caused by your antivirus application blocking necessary files. The game will start, but you will not be able to use plugins.\n\nPlease check our FAQ for more information.");

                    if (ex is HttpRequestException httpRequestException && httpRequestException.StatusCode.HasValue && (int)httpRequestException.StatusCode is 403 or 444 or 522)
                        ensurementErrorMessage = "错误: " + $"服务器返回了错误代码 {httpRequestException.StatusCode}.\n你的IP可能被WAF封禁, 请前往频道进行上报." + Environment.NewLine + ensurementErrorMessage;
                    else
                        ensurementErrorMessage = "错误: " + ex.Message + Environment.NewLine + ensurementErrorMessage;

                    DialogBuilder
                        .NewFrom(ensurementErrorMessage)
                        .WithIcon(DialogIcon.Warning)
                        .WithButtons(DialogButtons.OK)
                        .WithShowHelpLinks()
                        .Show(_dialogService);
                }
            }

            AppServices.Platform.GameRuntime?.ConfigureMacDxmt(new MacDxmtOptions(
                _settings.MacMetalFxSpatialEnabled ?? false,
                _settings.MacMetalFxSpatialUpscaleFactor ?? 2.0,
                _settings.MacDxmtMaxFrameRate ?? 0,
                _settings.MacRetinaMode, _settings.MacMetalHud ?? false, _settings.MacMSync ?? true));
                AppServices.Platform.GameRuntime?.ConfigureEnvironment(_settings.UnixWineDebug, _settings.UnixEnvironment);
            var gameRunner = AppServices.Platform.CreateGameRunner(dalamudLauncher, dalamudOk, LauncherAppState.DalamudUpdater.Runtime);
            stopwatch.Stop();
            if (stopwatch.Elapsed > TimeSpan.FromMinutes(5))
            {
                _dialogService.Show("会话已过期,请重新登录", "XIVLauncherCN", DialogButtons.OK, DialogIcon.Warning);
                return null;
            }

            // We won't do any sanity checks here anymore, since that should be handled in StartLogin
            var launched = Launcher.LaunchGameSdo(gameRunner,
                                                  loginResult.OauthLogin.SessionId,
                                                  loginResult.OauthLogin.SndaId,
                                                  loginResult.DcTravelPort,
                                                  Area.Areaid,
                                                  Area.AreaLobby,
                                                  Area.AreaGm,
                                                  Area.AreaConfigUpload,
                                                  Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(loginResult.Areas, XIVLauncher.Common.Serialization.CommonJsonContext.Default.SdoAreaArray))),
                                                  _settings.AdditionalLaunchArgs,
                                                  _settings.GamePath,
                                                  _settings.EncryptArgumentsV2.GetValueOrDefault(true),
                                                  _settings.DpiAwareness.GetValueOrDefault(DpiAwareness.Unaware));

            await Troubleshooting.LogTroubleshootingAsync().ConfigureAwait(false);

            if (launched is not Process gameProcess)
            {
                Log.Information("GameProcess was null...");
                await RunOnUiThreadAsync(() => IsLoggingIn = false).ConfigureAwait(false);
                return null;
            }

            var addonMgr = new AddonManager();

            try
            {
                _settings.AddonList ??= new List<AddonEntry>();

                var addons = _settings.AddonList.Where(x => x.IsEnabled).Select(x => x.Addon).Cast<IAddon>().ToList();

                addonMgr.RunAddons(gameProcess.Id, addons);
            }
            catch (Exception ex)
            {
                DialogBuilder
                    .NewFrom(ex, "Addons")
                    .WithAppendText("\n\n")
                    .WithAppendText(Loc.Localize("AddonLoadError",
                                                 "This could be caused by your antivirus, please check its logs and add any needed exclusions."))
                    .Show(_dialogService);

                await RunOnUiThreadAsync(() => IsLoggingIn = false).ConfigureAwait(false);

                addonMgr.StopAddons();
            }

            Log.Debug("Waiting for game to exit");
            await gameProcess.WaitForExitAsync().ConfigureAwait(false);
            Log.Verbose("Game has exited");

            if (addonMgr.IsRunning)
                addonMgr.StopAddons();

            try
            {
                if (LauncherAppState.Steam.IsValid)
                {
                    LauncherAppState.Steam.Shutdown();
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Could not shut down Steam");
            }

            return gameProcess;
        }

        private bool ShowBootPatchErrorIfNeeded(Launcher.LoginResult loginResult)
        {
            if (loginResult.State != Launcher.LoginState.NeedsPatchBoot)
                return false;

            _dialogService.Show(
                Loc.Localize("EverythingIsFuckedMessage",
                    "Certain essential game files were modified/broken by a third party and the game can neither update nor start.\nYou have to reinstall the game to continue.\n\nIf this keeps happening, please contact us via Discord."),
                "Error", DialogButtons.OK, DialogIcon.Error);
            return true;
        }

        private async Task<bool> TryRepairGameAsync(CancellationToken cancellationToken = default)
        {
            var loginResult = await Launcher.CheckGameUpdate(Area, _settings.GamePath, forceBaseVersion: true).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested || ShowBootPatchErrorIfNeeded(loginResult))
                return false;

            if (loginResult.State != Launcher.LoginState.NeedsPatchGame)
            {
                _dialogService.Show(
                    Loc.Localize("LoginRepairResponseIsNotNeedsPatchGame",
                        "The server sent an incorrect response - the repair cannot proceed."),
                    "Error", DialogButtons.OK, DialogIcon.Error);
                return false;
            }

            try
            {
                if (!await RepairGame(loginResult).ConfigureAwait(false) || cancellationToken.IsCancellationRequested)
                    return false;

                ActivateRequested?.Invoke();
                return true;
            }
            catch (Exception ex)
            {
                DialogBuilder.NewFrom(ex, "TryRepairGameAsync").Show(_dialogService);
                return false;
            }
        }

        private static Mutex TryAcquirePatchLock()
        {
            // Keep the named handle alive without taking thread ownership across awaits.
            var mutex = new Mutex(false, "XivLauncherIsPatching", out var createdNew);
            if (createdNew)
                return mutex;

            mutex.Dispose();
            return null;
        }

        private async Task<bool> RepairGame(Launcher.LoginResult loginResult)
        {
            var doLogin = false;
            using var patchLock = TryAcquirePatchLock();

            if (patchLock != null)
            {
                Debug.Assert(loginResult.PendingPatches != null, "loginResult.PendingPatches != null");
                Debug.Assert(loginResult.PendingPatches.Length != 0, "loginResult.PendingPatches.Length != 0");

                Log.Information("STARTING REPAIR");

                if (!AppUtil.TryYellOnGameFilesBeingOpen(n => n switch
                    {
                        1 => Loc.Localize("GameRepairProcessExitRequired1",
                            "Close the following application to repair the game."),
                        _ => string.Format(Loc.Localize("GameRepairProcessExitRequiredPlural",
                            "Close the following applications to repair the game.")),
                    }))
                    return false;

                using var verify = new PatchVerifier(CommonSettings.Instance, loginResult, TimeSpan.FromMilliseconds(100), Constants.MaxExpansion, external: OperatingSystem.IsWindows());

                HideRequested?.Invoke();
                IsEnabled = false;

                var progressDialog = _windowService.CreateGameRepairProgress(verify);
                progressDialog.Show();
                progressDialog.Activate();

                for (bool doVerify = true; doVerify;)
                {
                    progressDialog.Show();

                    verify.Start();
                    await verify.WaitForCompletion().ConfigureAwait(false);

                    progressDialog.Hide();

                    switch (verify.State)
                    {
                        case PatchVerifier.VerifyState.Done:
                            switch (DialogBuilder
                                .NewFrom(verify.NumBrokenFiles switch
                                {
                                    0 => Loc.Localize("GameRepairSuccess0", "All game files seem to be valid."),
                                    1 => Loc.Localize("GameRepairSuccess1", "XIVLauncher has successfully repaired 1 game file."),
                                    _ => string.Format(Loc.Localize("GameRepairSuccessPlural", "XIVLauncher has successfully repaired {0} game files."), verify.NumBrokenFiles),
                                })
                                .WithAppendText(verify.MovedFiles.Count switch
                                {
                                    0 => "",
                                    1 => "\n\n" + string.Format(Loc.Localize("GameRepairSuccessMoved1", "Additionally, 1 file that did not come with the original game installation has been moved to {0}.\nIf you were using ReShade, you will have to reinstall it."), verify.MovedFileToDir),
                                    _ => "\n\n" + string.Format(Loc.Localize("GameRepairSuccessMovedPlural", "Additionally, {0} files that did not come with the original game installation have been moved to {1}.\nIf you were using ReShade, you will have to reinstall it."), verify.MovedFiles.Count, verify.MovedFileToDir),
                                })
                                .WithDescription(verify.MovedFiles.Any() ? string.Join("\n", verify.MovedFiles.Select(x => $"* {x}")) : null)
                                .WithIcon(DialogIcon.Information)
                                .WithButtons(DialogButtons.YesNoCancel)
                                .WithYesButtonText(Loc.Localize("GameRepairSuccess_LaunchGame", "_Launch game"))
                                .WithNoButtonText(Loc.Localize("GameRepairSuccess_VerifyAgain", "_Verify again"))
                                .WithCancelButtonText(Loc.Localize("GameRepairSuccess_Close", "_Close"))
                                .Show(_dialogService))
                            {
                                case DialogResult.Yes:
                                    doLogin = true;
                                    doVerify = false;
                                    break;
                                case DialogResult.No:
                                    doLogin = false;
                                    doVerify = true;
                                    break;
                                case DialogResult.Cancel:
                                    doLogin = doVerify = false;
                                    break;
                            }
                            break;

                        case PatchVerifier.VerifyState.Error:
                            doLogin = false;
                            if (verify.LastException is NoVersionReferenceException)
                            {
                                doVerify = DialogBuilder
                                    .NewFrom(Loc.Localize("NoVersionReferenceError",
                                        "The version of the game you are on cannot be repaired by XIVLauncher yet, as reference information is not yet available.\nPlease try again later."))
                                    .WithIcon(DialogIcon.Warning)
                                    .WithButtons(DialogButtons.OKCancel)
                                    .WithOkButtonText(Loc.Localize("GameRepairSuccess_TryAgain", "_Try again"))
                                    .Show(_dialogService) == DialogResult.OK;
                            }
                            // Seemingly no better way to detect this, probably brittle if this is localized
                            else if (verify.LastException != null && verify.LastException.ToString().Contains("Data error"))
                            {
                                doVerify = new DialogBuilder()
                                           .WithText(Loc.Localize("GameRepairError_DataError", "Your hard drive reported an error while checking game files. XIVLauncher cannot repair this installation, as the error may indicate a physical issue with your hard drive.\nPlease check your drive's health, or try to update its firmware.\nReinstalling the game in a new location may solve this issue temporarily."))
                                           .WithExitOnClose(DialogExitOnCloseMode.DontExitOnClose)
                                           .WithIcon(DialogIcon.Error)
                                           .WithShowHelpLinks(true)
                                           .WithShowDiscordLink(true)
                                           .WithShowNewGitHubIssue(false)
                                           .WithButtons(DialogButtons.OKCancel)
                                           .WithOkButtonText(Loc.Localize("GameRepairSuccess_TryAgain", "_Try again"))
                                           .Show(_dialogService) == DialogResult.OK;
                            }
                            else
                            {
                                doVerify = DialogBuilder
                                    .NewFrom(verify.LastException, "PatchVerifier")
                                    .WithAppendText("\n\n")
                                    .WithAppendText(Loc.Localize("GameRepairError", "An error occurred while repairing the game files.\nYou may have to reinstall the game."))
                                    .WithIcon(DialogIcon.Warning)
                                    .WithButtons(DialogButtons.OKCancel)
                                    .WithOkButtonText(Loc.Localize("GameRepairSuccess_TryAgain", "_Try again"))
                                    .Show(_dialogService) == DialogResult.OK;
                            }
                            break;

                        case PatchVerifier.VerifyState.Cancelled:
                            doLogin = doVerify = false;
                            break;
                    }
                }

                progressDialog.Close();
            }
            else
            {
                _dialogService.Show(Loc.Localize("PatcherAlreadyInProgress", "XIVLauncher is already patching your game in another instance. Please check if XIVLauncher is still open."), "XIVLauncherCN", DialogButtons.OK, DialogIcon.Error);
            }

            return doLogin;
        }

        private Task<bool> InstallGamePatch(Launcher.LoginResult loginResult)
        {
            if (loginResult.State != Launcher.LoginState.NeedsPatchGame)
                throw new ArgumentException(@"loginResult.State != Launcher.LoginState.NeedsPatchGame", nameof(loginResult));

            if (loginResult.PendingPatches == null)
                throw new ArgumentException(@"loginResult.PendingPatches == null", nameof(loginResult));

            if (loginResult.PendingPatches.Length == 0)
                throw new ArgumentException(@"loginResult.PendingPatches.Length == 0", nameof(loginResult));

            return TryHandlePatchAsync(Repository.Ffxiv, loginResult.PendingPatches, loginResult.UniqueId);
        }

        private bool IsGameOpen() => GameHelpers.CheckIsGameOpen(AppServices.Platform.GameRuntime, _settings.GamePath);

        private async Task<bool> TryHandlePatchAsync(Repository repository, PatchListEntry[] pendingPatches, string sid)
        {
            using var patchLock = TryAcquirePatchLock();

            if (patchLock == null)
            {
                _dialogService.Show(Loc.Localize("PatcherAlreadyInProgress", "XIVLauncher is already patching your game in another instance. Please check if XIVLauncher is still open."), "XIVLauncherCN", DialogButtons.OK, DialogIcon.Error);
                _appLifetime.Exit(0);
                return false; // This line will not be run.
            }

            while (IsGameOpen())
            {
                if (DialogBuilder
                    .NewFrom(Loc.Localize("GameIsOpenError",
                        "The game and/or the official launcher are open. XIVLauncher cannot patch the game if this is the case.\nPlease close the official launcher and try again."))
                    .WithIcon(DialogIcon.Warning)
                    .WithButtons(DialogButtons.OKCancel)
                    .WithOkButtonText(Loc.Localize("Refresh", "_Refresh"))
                    .WithDefaultResult(DialogResult.OK)
                    .Show(_dialogService) == DialogResult.Cancel)
                {
                    return false;
                }
            }

            if (!AppUtil.TryYellOnGameFilesBeingOpen(n => n switch
                {
                    1 => Loc.Localize("GameUpdateExitRequired1",
                        "Close the following application to patch the game."),
                    _ => string.Format(Loc.Localize("GameUpdateExitRequiredPlural",
                        "Close the following applications to patch the game.")),
                }))
                return false;

            using var installer = new Common.Game.Patch.PatchInstaller(_settings.KeepPatches ?? false);
            var patcher = new PatchManager(_settings.PatchAcquisitionMethod ?? AcquisitionMethod.Aria, _settings.SpeedLimitBytes,
                repository, pendingPatches, _settings.GamePath, _settings.PatchPath, installer, Launcher, sid);
            patcher.OnFail += PatcherOnFail;
            installer.OnFail += InstallerOnFail;

            HideRequested?.Invoke();

            var progressDialog = _windowService.CreatePatchDownloadProgress(patcher);
            progressDialog.Show();
            progressDialog.Activate();

            try
            {
                await patcher.PatchAsync(new FileInfo(Path.Combine(Paths.RoamingPath, "aria2.log")), external: OperatingSystem.IsWindows()).ConfigureAwait(false);
                return true;
            }
            catch (PatchInstallerException ex)
            {
                var message = Loc.Localize("PatchManNoInstaller",
                    "The patch installer could not start correctly.\n{0}\n\nIf you have denied access to it, please try again. If this issue persists, please contact us via Discord.");

                _dialogService.Show(string.Format(message, ex.Message), "XIVLauncher Error", DialogButtons.OK,
                    DialogIcon.Error);
            }
            catch (NotEnoughSpaceException sex)
            {
                var bytesRequired = ApiHelpers.BytesToString(sex.BytesRequired);
                var bytesFree = ApiHelpers.BytesToString(sex.BytesFree);

                switch (sex.Kind)
                {
                    case NotEnoughSpaceException.SpaceKind.Patches:
                        _dialogService.Show(string.Format(Loc.Localize("FreeSpaceError", "There is not enough space on your drive to download patches.\n\nYou can change the location patches are downloaded to in the settings.\n\nRequired:{0}\nFree:{1}"), bytesRequired, bytesFree), "XIVLauncher Error", DialogButtons.OK, DialogIcon.Error);
                        break;

                    case NotEnoughSpaceException.SpaceKind.AllPatches:
                        _dialogService.Show(string.Format(Loc.Localize("FreeSpaceErrorAll", "There is not enough space on your drive to download all patches.\n\nYou can change the location patches are downloaded to in the XIVLauncher settings.\n\nRequired:{0}\nFree:{1}"), bytesRequired, bytesFree), "XIVLauncher Error", DialogButtons.OK, DialogIcon.Error);
                        break;

                    case NotEnoughSpaceException.SpaceKind.Game:
                        _dialogService.Show(string.Format(Loc.Localize("FreeSpaceGameError", "There is not enough space on your drive to install patches.\n\nYou can change the location the game is installed to in the settings.\n\nRequired:{0}\nFree:{1}"), bytesRequired, bytesFree), "XIVLauncher Error", DialogButtons.OK, DialogIcon.Error);
                        break;

                    default:
                        Debug.Assert(false, "HandlePatchAsync:Invalid NotEnoughSpaceException.SpaceKind value.");
                        break;
                }
            }
            catch (Exception ex)
            {
                DialogBuilder.NewFromUnexpectedException(ex, "HandlePatchAsync")
                    .Show(_dialogService);
            }
            finally
            {
                progressDialog.Hide();
                progressDialog.Close();
            }

            return false;
        }

        private void PatcherOnFail(PatchListEntry patch, string context)
        {
            var dlFailureLoc = Loc.Localize("PatchManDlFailure",
                "XIVLauncher could not verify the downloaded game files. Please restart and try again.\n\nThis usually indicates a problem with your internet connection.\n\nContext: {0}\n{1}");

            var sdoPatchMissingFailureLoc = Loc.Localize("SdoPatchMissing",
                "游戏补丁列表的早期补丁被删除，导致无法通过补丁安装游戏，请手动安装游戏客户端并设置包含 game 文件夹的游戏路径。\nContext: {0}\n{1}");

            var versionId = patch?.VersionId ?? string.Empty;
            var errorMsg = versionId == "2014.03.24.0001.000" ? sdoPatchMissingFailureLoc : dlFailureLoc;
            _dialogService.Show(string.Format(errorMsg, context, versionId), "XIVLauncher Error", DialogButtons.OK, DialogIcon.Error);

            _appLifetime.Exit(-1);
        }

        private void InstallerOnFail()
        {
            try
            {
                // Reset UID cache, we need users to log in again
                LauncherAppState.UniqueIdCache.Reset();
            }
            catch
            {
                // ignored
            }

            _dialogService.Show(
                Loc.Localize("PatchInstallerInstallFailed", "The patch installer ran into an error.\nPlease report this error.\n\nPlease try again or use the official launcher."),
                "XIVLauncher Error", DialogButtons.OK, DialogIcon.Error);

            _appLifetime.Exit(0);
        }
    }
}
