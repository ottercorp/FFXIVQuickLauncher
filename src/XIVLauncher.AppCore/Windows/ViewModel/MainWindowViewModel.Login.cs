using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CheapLoc;
using Serilog;
using XIVLauncher.Accounts;
using XIVLauncher.Common;
using XIVLauncher.Common.Game;
using XIVLauncher.Common.Game.Exceptions;
using XIVLauncher.Common.Game.WeGame;
using XIVLauncher.Common.Util;
using XIVLauncher.Game;
using XIVLauncher.Services;

namespace XIVLauncher.Windows.ViewModel
{
    public partial class MainWindowViewModel
    {
        private async Task ExecuteLoginCommandAsync(AfterLoginAction action)
        {
            try
            {
                if (action == AfterLoginAction.CancelLogin)
                {
                    CancelLogin();
                    return;
                }

                if (IsLoggingIn)
                    return;

                if (action == AfterLoginAction.Start)
                    LoginMessage = string.Empty;

                if (IsAutoLogin && _settings.HasShownAutoLaunchDisclaimer.GetValueOrDefault(false) == false)
                {
                    await DialogBuilder
                        .NewFrom(Loc.Localize("AutoLoginIntro", "You are enabling Auto-Login.\nThis means that XIVLauncher will always log you in with the current account and you will not see this window.\n\nTo change settings and accounts, you have to hold the shift button on your keyboard while clicking the XIVLauncher icon."))
                        .ShowAsync(_dialogService);

                    _settings.HasShownAutoLaunchDisclaimer = true;
                }

                if (GameHelpers.CheckIsGameOpen() && action == AfterLoginAction.Repair)
                {
                    await DialogBuilder
                        .NewFrom(Loc.Localize("GameIsOpenRepairError", "The game and/or the official launcher are open. XIVLauncher cannot repair the game if this is the case.\nPlease close them and try again."))
                        .WithIcon(DialogIcon.Warning)
                        .ShowAsync(_dialogService);

                    return;
                }

                if (action == AfterLoginAction.Repair)
                {
                    var res = await DialogBuilder
                        .NewFrom(Loc.Localize("GameRepairDisclaimer", "XIVLauncher will now try to find corrupted game files and repair them.\nIf you use any TexTools mods, this will replace all of them and restore the game to its initial state.\n\nDo you want to continue?"))
                        .WithButtons(DialogButtons.YesNo)
                        .WithIcon(DialogIcon.Question)
                        .ShowAsync(_dialogService);

                    if (res == DialogResult.No)
                        return;
                }

                await TryLoginAsync(SelectedLoginType?.LoginType ?? LoginType.SdoSlide, Username, Password, IsFastLogin, action);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Unexpected error while executing login command {Action}", action);
                DialogBuilder.NewFromUnexpectedException(ex, "GetLoginFunc/Task")
                    .Show(_dialogService);
            }
        }

        public async Task TryLoginAsync(
            LoginType loginType,
            string username,
            string password,
            bool doingAutoLogin,
            AfterLoginAction action)
        {
            var currentCard = LoginCard.MainPage;
            CancellationTokenSource loginCts = null;
            var started = false;

            await RunOnUiThreadAsync(() =>
            {
                if (IsLoggingIn)
                    return;

                IsLoadingDialogCancelVisible = false;
                IsEnabled = false;
                currentCard = (LoginCard)LoginCardTransitionerIndex;
                SwitchCard(loginType == LoginType.SdoQrCode ? LoginCard.ScanQrCode : LoginCard.Logining);
                loginCts = ResetLoginCts();
                IsLoggingIn = true;
                started = true;
            });

            if (!started)
                return;

            try
            {
                await Login(loginType, username, password, doingAutoLogin, action, loginCts).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                DialogBuilder.NewFromUnexpectedException(ex, "GetLoginFunc/Task")
                    .Show(_dialogService);
            }
            finally
            {
                await RunOnUiThreadAsync(() =>
                {
                    DisposeLoginCts();
                    SwitchCard(currentCard);
                    IsLoggingIn = false;
                    IsEnabled = true;
                }).ConfigureAwait(false);

                ReloadHeadlinesRequested?.Invoke();
                ActivateRequested?.Invoke();
            }
        }

        public void CancelLogin()
        {
            lock (_loginCtsLock)
            {
                if (_loginCts != null)
                {
                    Log.Information("取消登陆");
                    try
                    {
                        _loginCts.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }
            }
        }

        private CancellationTokenSource ResetLoginCts()
        {
            lock (_loginCtsLock)
            {
                if (_loginCts != null)
                {
                    try
                    {
                        _loginCts.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                    }

                    _loginCts.Dispose();
                }

                _loginCts = new CancellationTokenSource();
                return _loginCts;
            }
        }

        private void DisposeLoginCts()
        {
            lock (_loginCtsLock)
            {
                if (_loginCts != null)
                {
                    _loginCts.Dispose();
                    _loginCts = null;
                }
            }
        }

        private async Task<string> EnsureWeGameLauncherPathAsync()
        {
            var current = _settings.WeGameLauncherPath;
            if (WeGamePathValidator.IsValidSdologinDir(current))
                return current;

            var root = await _filePickerService.PickFolderAsync(new FolderPickerOptions
            {
                EnsurePathExists = true,
                Title = "请选择 WeGame 版最终幻想 14 安装目录",
            }).ConfigureAwait(false);

            if (string.IsNullOrEmpty(root))
                return null;

            if (!WeGamePathValidator.IsValidGameRoot(root))
            {
                _dialogService.Show(
                    "未识别为 WeGame 版最终幻想 14 安装目录, 请确认所选路径。",
                    "WeGame 登录", DialogButtons.OK, DialogIcon.Error);
                return null;
            }

            var sdologinDir = WeGamePathValidator.DeriveSdologinDir(root);
            if (!WeGamePathValidator.IsValidSdologinDir(sdologinDir))
            {
                _dialogService.Show(
                    $"未在 {sdologinDir} 下找到 sdologin.exe, 请确认所选路径完整。",
                    "WeGame 登录", DialogButtons.OK, DialogIcon.Error);
                return null;
            }

            _settings.WeGameLauncherPath = sdologinDir;
            return sdologinDir;
        }

        private async Task<bool> TryElevatedCopyAsync(VersionDllPermissionDeniedException ex, CancellationToken cancellationToken)
        {
            var ask = DialogBuilder
                .NewFrom("写入 WeGame 安装目录失败, 需要管理员权限。\n" +
                         "点击\"确定\"后系统会弹出权限确认窗口, 请同意继续。")
                .WithIcon(DialogIcon.Warning)
                .WithButtons(DialogButtons.OKCancel)
                .WithCaption("WeGame 登录")
                .Show(_dialogService);

            if (ask != DialogResult.OK)
                return false;

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/C copy /Y \"{ex.Source}\" \"{ex.Destination}\"",
                Verb = "runas",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                CreateNoWindow = true,
            };

            try
            {
                using var proc = Process.Start(psi);
                if (proc == null)
                {
                    _dialogService.Show("启动复制进程失败。", "WeGame 登录",
                        DialogButtons.OK, DialogIcon.Error);
                    return false;
                }

                await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

                if (proc.ExitCode != 0 ||
                    !WeGameLoginCapturer.HashEquals(ex.Source, ex.Destination))
                {
                    _dialogService.Show("复制 version.dll 失败, 请稍后再试。",
                        "WeGame 登录", DialogButtons.OK, DialogIcon.Error);
                    return false;
                }

                return true;
            }
            catch (Win32Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 现代模式阶段一：仅完成账号认证并保存凭据，成功后进入登录后的大厅主页，不立即启动游戏。
        /// </summary>
        private async Task ExecuteModernSignInCommandAsync()
        {
            if (IsLoggingIn || IsLaunchingGame)
                return;

            var loginType = SelectedLoginType?.LoginType ?? LoginType.SdoSlide;
            var username = Username;
            var password = Password;
            var doingAutoLogin = IsFastLogin;

            CancellationTokenSource loginCts = null;
            var started = false;

            await RunOnUiThreadAsync(() =>
            {
                if (IsLoggingIn || IsLaunchingGame)
                    return;

                LoginMessage = string.Empty;
                IsLoadingDialogCancelVisible = false;
                IsEnabled = false;
                SwitchCard(loginType == LoginType.SdoQrCode ? LoginCard.ScanQrCode : LoginCard.Logining);
                loginCts = ResetLoginCts();
                IsLoggingIn = true;
                started = true;
            });

            if (!started)
                return;

            var signedIn = false;
            try
            {
                var (loginResult, effectiveAction) = await AuthenticateAndSaveAccountAsync(
                    loginType,
                    username,
                    password,
                    doingAutoLogin,
                    AfterLoginAction.Start,
                    loginCts).ConfigureAwait(false);

                if (loginResult == null)
                    return;

                if (loginResult.State == Launcher.LoginState.Ok)
                {
                    var accountName = AccountManager?.CurrentAccount?.DisplayName;
                    if (string.IsNullOrWhiteSpace(accountName))
                        accountName = !string.IsNullOrWhiteSpace(username) ? username : loginResult.OauthLogin?.SndaId;

                    var areaName = loginResult.Area?.AreaName ?? Area?.AreaName;
                    var summary = string.IsNullOrWhiteSpace(areaName)
                        ? accountName ?? string.Empty
                        : string.IsNullOrWhiteSpace(accountName)
                            ? areaName
                            : $"{accountName} · {areaName}";

                    await RunOnUiThreadAsync(() =>
                    {
                        _modernLoginResult = loginResult;
                        ModernLoggedInAccountSummary = summary;
                        IsModernLoggedIn = true;
                    }).ConfigureAwait(false);

                    signedIn = true;
                }
                else
                {
                    // 需要更新游戏或存在账号服务异常时，沿用原有补丁安装与错误提示流程，停留在登录页
                    await TryProcessLoginResult(loginResult, false, effectiveAction).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Unexpected error while executing modern sign-in");
                DialogBuilder.NewFromUnexpectedException(ex, "ModernSignIn")
                    .Show(_dialogService);
            }
            finally
            {
                await RunOnUiThreadAsync(() =>
                {
                    DisposeLoginCts();
                    SwitchCard(LoginCard.MainPage);
                    IsLoggingIn = false;
                    IsEnabled = true;
                }).ConfigureAwait(false);

                if (signedIn)
                {
                    ReloadHeadlinesRequested?.Invoke();
                }

                ActivateRequested?.Invoke();
            }
        }

        /// <summary>
        /// 现代模式阶段二：在已登录主页中启动游戏、执行修复或仅检查更新。
        /// </summary>
        private async Task ExecuteModernLaunchCommandAsync(AfterLoginAction action)
        {
            if (IsLoggingIn || IsLaunchingGame || !IsModernLoggedIn)
                return;

            try
            {
                if (GameHelpers.CheckIsGameOpen() && action == AfterLoginAction.Repair)
                {
                    await DialogBuilder
                        .NewFrom(Loc.Localize("GameIsOpenRepairError", "The game and/or the official launcher are open. XIVLauncher cannot repair the game if this is the case.\nPlease close them and try again."))
                        .WithIcon(DialogIcon.Warning)
                        .ShowAsync(_dialogService);

                    return;
                }

                if (action == AfterLoginAction.Repair)
                {
                    var res = await DialogBuilder
                        .NewFrom(Loc.Localize("GameRepairDisclaimer", "XIVLauncher will now try to find corrupted game files and repair them.\nIf you use any TexTools mods, this will replace all of them and restore the game to its initial state.\n\nDo you want to continue?"))
                        .WithButtons(DialogButtons.YesNo)
                        .WithIcon(DialogIcon.Question)
                        .ShowAsync(_dialogService);

                    if (res == DialogResult.No)
                        return;
                }

                var started = false;
                await RunOnUiThreadAsync(() =>
                {
                    if (IsLoggingIn || IsLaunchingGame || !IsModernLoggedIn)
                        return;

                    IsLaunchingGame = true;
                    IsEnabled = false;
                    started = true;
                });

                if (!started)
                    return;

                try
                {
                    var cachedResult = _modernLoginResult;
                    if (cachedResult == null)
                    {
                        await RunOnUiThreadAsync(ResetModernSession).ConfigureAwait(false);
                        return;
                    }

                    Launcher.LoginResult resultToProcess;
                    if (action is AfterLoginAction.Repair or AfterLoginAction.UpdateOnly)
                    {
                        await Task.Run(() => ProblemCheck.RunCheck(_dialogService, _appLifetime)).ConfigureAwait(false);
                        if (!HandleBootCheck())
                            return;

                        if (Area == null || Area.Areaid == "-1")
                        {
                            _dialogService.Show("未能获取到服务器列表,无法检查更新", "XIVLauncherCN", DialogButtons.OK, DialogIcon.Error);
                            return;
                        }

                        var checkResult = await Launcher.CheckGameUpdate(Area, _settings.GamePath, action == AfterLoginAction.Repair).ConfigureAwait(false);
                        checkResult.Area = Area;
                        checkResult.Areas = SdoAreas.ToArray();
                        checkResult.OauthLogin = cachedResult.OauthLogin;
                        checkResult.DcTravelPort = cachedResult.DcTravelPort;
                        resultToProcess = checkResult;
                    }
                    else
                    {
                        cachedResult.Area = Area ?? cachedResult.Area;
                        cachedResult.Areas = SdoAreas.Count > 0 ? SdoAreas.ToArray() : cachedResult.Areas;
                        resultToProcess = cachedResult;
                    }

                    bool shouldExitLauncher = await TryProcessLoginResult(resultToProcess, false, action).ConfigureAwait(false);

                    if (shouldExitLauncher)
                    {
                        if (_settings.ExitLauncherAfterGameExit ?? true)
                        {
                            _appLifetime.Exit(0);
                            return;
                        }

                        // 游戏正常退出且启动器保持开启时，清理已消费的一次性登录会话并返回登录页
                        await RunOnUiThreadAsync(ResetModernSession).ConfigureAwait(false);
                    }
                }
                finally
                {
                    await RunOnUiThreadAsync(() =>
                    {
                        IsLaunchingGame = false;
                        IsEnabled = true;
                    }).ConfigureAwait(false);

                    ReloadHeadlinesRequested?.Invoke();
                    ActivateRequested?.Invoke();
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Unexpected error while launching game in modern mode ({Action})", action);
                DialogBuilder.NewFromUnexpectedException(ex, "ModernLaunch")
                    .Show(_dialogService);
            }
        }

        private async Task Login(
            LoginType loginType,
            string username,
            string inputPassword,
            bool doingAutoLogin,
            AfterLoginAction action,
            CancellationTokenSource loginCts)
        {
            var (loginResult, effectiveAction) = await AuthenticateAndSaveAccountAsync(
                loginType,
                username,
                inputPassword,
                doingAutoLogin,
                action,
                loginCts).ConfigureAwait(false);

            if (loginResult == null)
                return;

            bool shouldExitLauncher = await TryProcessLoginResult(loginResult, false, effectiveAction).ConfigureAwait(false);

            if (shouldExitLauncher && (_settings.ExitLauncherAfterGameExit ?? true))
                _appLifetime.Exit(0);
        }

        private async Task<(Launcher.LoginResult Result, AfterLoginAction EffectiveAction)> AuthenticateAndSaveAccountAsync(
            LoginType loginType,
            string username,
            string inputPassword,
            bool doingAutoLogin,
            AfterLoginAction action,
            CancellationTokenSource loginCts)
        {
            await Task.Run(() => ProblemCheck.RunCheck(_dialogService, _appLifetime)).ConfigureAwait(false);

            var bootRes = HandleBootCheck();

            if (!bootRes)
                return (null, action);

            var cutoffText = Loc.Localize("KillswitchText", "XIVLauncher cannot start the game at this time, as there were changes to the login process during a recent patch." +
                                                            "\nWe need to adjust to these changes and verify that our adjustments are safe before we can re-enable the launcher. Please try again later." +
                                                            "\n\nWe apologize for these circumstances.\n\nYou can use the \"Official Launcher\" button below to start the official launcher." +
                                                            "\n");

            if (!string.IsNullOrEmpty(Updates.UpdateLease?.CutOffBootver) && !EnvironmentSettings.IsNoKillswitch)
            {
                var bootver = SeVersion.Parse(Repository.Boot.GetVer(_settings.GamePath));
                var cutoff = SeVersion.Parse(Updates.UpdateLease.CutOffBootver);

                if (bootver > cutoff)
                {
                    _dialogService.Show(cutoffText, "XIVLauncherCN", DialogButtons.OK, DialogIcon.None, showHelpLinks: false, showDiscordLink: true, showOfficialLauncher: true);

                    _appLifetime.Exit(0);
                    return (null, action);
                }
            }

            if (Area == null || Area.Areaid == "-1")
            {
                _dialogService.Show(
                    "未能获取到服务器列表,无法登陆",
                    "XIVLauncherCN", DialogButtons.OK, DialogIcon.Error);
                return (null, action);
            }

            if (Repository.Ffxiv.GetVer(_settings.GamePath) == Constants.BASE_GAME_VERSION &&
                _settings.UniqueIdCacheEnabled)
            {
                _dialogService.Show(
                    Loc.Localize("UidCacheInstallError",
                                 "You enabled the UID cache in the patcher settings.\nThis setting does not allow you to reinstall the game.\n\nIf you want to reinstall the game, please take care to disable it first."),
                    "XIVLauncher Error", DialogButtons.OK, DialogIcon.Error);

                return (null, action);
            }

            if (!doingAutoLogin) _settings.AutologinEnabled = IsAutoLogin;
            _settings.FastLogin = IsFastLogin;
            _settings.UseWeGameSid = IsUseSid;

            // 登录入口统一为 WeGameToken; 是否用 SID 完全取决于"使用SID"复选框(持久化在 _settings.UseWeGameSid)。
            var useSid = IsUseSid;

            var finalLoginType = loginType;
            var serect = string.Empty;
            inputPassword = (inputPassword == PresudoPassword) ? string.Empty : inputPassword?.Trim();

            var accountType = loginType switch
            {
                LoginType.WeGameSid or LoginType.WeGameToken => XivAccountType.WeGame,
                LoginType.SdoStatic or LoginType.SdoSlide or LoginType.SdoQrCode => XivAccountType.Sdo
            };

            XivAccount savedAccount = null;

            try
            {
                savedAccount = AccountManager.Accounts.FirstOrDefault(x => x.UserName == username && x.AccountType == accountType);
                switch (loginType)
                {
                    case LoginType.SdoStatic:
                        if (!string.IsNullOrEmpty(inputPassword))
                        {
                            serect = inputPassword;
                        }
                        else if (savedAccount != null)
                        {
                            serect = await AccountManager.Decrypt(savedAccount.Password).ConfigureAwait(false);
                        }
                        ArgumentException.ThrowIfNullOrEmpty(username, "静态登录用户名");
                        ArgumentException.ThrowIfNullOrEmpty(serect, "静态登录密码");
                        finalLoginType = LoginType.SdoStatic;
                        break;

                    case LoginType.WeGameSid:
                    case LoginType.WeGameToken:
                    {
                        // 合并后的 WeGame 登录: 一律从命名管道抓 token 换票登录, 不再从进程读取 SID。
                        // useSid 决定登录后保存/复用的是换出的 SID(LoginBySid) 还是 token(LoginByWeGameToken)。
                        if (!_settings.HasAgreeWeGameUsage.GetValueOrDefault(false))
                        {
                            var readWeGameUsageAsk = DialogBuilder
                                .NewFrom(
                                """
                        为保障您的账号安全，请在使用本功能前仔细阅读以下内容：
                        🔐 功能原理说明
                        本工具通过读取最终幻想14启动器与盛趣服务器通信的会话密钥实现登录和超域传送功能，不会对WeGame平台本身进行任何修改，也不会获取您的WeGame账号密码等敏感信息。
                        WeGame平台->最终幻想14启动器-(在此读取登录信息)->盛趣服务器
                        ⚠️ 注意事项
                        本功能尚在测试中，保存的密钥有效期尚未测试清楚，如遇到登录问题可以用官方客户端重新登录。
                        点击【确认使用】即表示您已理解：妥善保管设备安全是密钥有效性的最终保障
                        """)
                                .WithIcon(DialogIcon.Warning)
                                .WithButtons(DialogButtons.YesNo)
                                .WithYesButtonText("确认使用")
                                .WithCaption("WeGame 登录功能说明")
                                .WithYesCountdown(5)
                                .Show(_dialogService);

                            if (readWeGameUsageAsk == DialogResult.No)
                            {
                                _settings.HasAgreeWeGameUsage = false;
                                return (null, action);
                            }
                            _settings.HasAgreeWeGameUsage = true;
                        }

                        // 入口统一为 WeGameToken; 是否用 SID 取决于"使用SID"(useSid, 持久化在 _settings.UseWeGameSid)。
                        // 复用仅在命中已存账号时发生: 自动登录传入 UserName 能命中; 手动登录用户名留空命中不到 -> 走抓包。

                        // 1) 使用SID 且已存 SID: 直接 LoginBySid 复用, 不抓包也不联网换票(LoginBySid 需要真实 SndaId)。
                        if (useSid && savedAccount != null && !string.IsNullOrEmpty(savedAccount.TestSID))
                        {
                            serect = await AccountManager.Decrypt(savedAccount.TestSID).ConfigureAwait(false);
                            if (!string.IsNullOrEmpty(serect))
                            {
                                username = savedAccount.SndaId;
                                finalLoginType = LoginType.WeGameSid;
                                break;
                            }
                        }

                        // 2) 已存 token: 用 token 重新走 LoginByWeGameToken 刷新出新的 session id。
                        //    抓包模式走这里; "使用SID"但没有已存 SID 时也回退到这里(换票后会补存新 SID)。
                        //    注意: AutoLoginSessionKey 对 WeGame 登录方式无效, 不要回退到它。
                        if (savedAccount?.Password != null)
                        {
                            serect = await AccountManager.Decrypt(savedAccount.Password).ConfigureAwait(false);
                            if (!string.IsNullOrEmpty(serect))
                            {
                                if (string.IsNullOrEmpty(username))
                                    username = savedAccount.LoginAccount;
                                finalLoginType = LoginType.WeGameToken;
                                break;
                            }
                        }

                        // 3) 抓包: 从命名管道抓 token, 一律走 LoginByWeGameToken 换票登录。
                        //    使用SID模式也走这里换票, 成功后把换出的 SID 与 token 一起落盘(见保存块)。
                        var sdologinDir = await EnsureWeGameLauncherPathAsync().ConfigureAwait(false);
                        if (sdologinDir == null) return (null, action);

                        var captureProgress = new Progress<string>(msg => LoginMessage = msg);
                        var captured = false;
                        while (!captured)
                        {
                            try
                            {
                                var capturer = new WeGameLoginCapturer();
                                var (capUserId, capToken) = await capturer
                                    .CaptureAsync(sdologinDir, loginCts.Token, captureProgress)
                                    .ConfigureAwait(false);
                                username = capUserId;
                                serect = capToken;
                                finalLoginType = LoginType.WeGameToken;
                                captured = true;
                            }
                            catch (VersionDllPermissionDeniedException permEx)
                            {
                                if (!await TryElevatedCopyAsync(permEx, loginCts.Token).ConfigureAwait(false)) return (null, action);
                                // 复制完, 下个 while 循环重试 CaptureAsync
                            }
                            catch (WeGameCapturePipeBusyException)
                            {
                                _dialogService.Show(
                                    "命名管道 ApkalluCaller 已被另一个进程占用, 请确认是否同时启动了多个 XIVLauncherCN 后重试。",
                                    "WeGame 登录", DialogButtons.OK, DialogIcon.Warning);
                                return (null, action);
                            }
                            catch (Exception ex) when (loginCts.IsCancellationRequested)
                            {
                                Log.Information(ex, "手动取消 WeGame 登录抓取");
                                return (null, action);
                            }
                        }
                        break;
                    }

                    case LoginType.SdoSlide:
                        if (savedAccount != null && doingAutoLogin)
                        {
                            // 优先用 keepLoginKey 走 /authen/v2/fastInLogin 免密续期；旧账号无 keepLoginKey 时回退 autoLoginSessionKey。
                            if (!string.IsNullOrEmpty(savedAccount.KeepLoginKey))
                            {
                                serect = await AccountManager.Decrypt(savedAccount.KeepLoginKey).ConfigureAwait(false);
                                finalLoginType = LoginType.KeepLoginKeySession;
                            }
                            else
                            {
                                serect = await AccountManager.Decrypt(savedAccount.AutoLoginSessionKey).ConfigureAwait(false);
                                finalLoginType = LoginType.AutoLoginSession;
                            }
                        }
                        if (string.IsNullOrEmpty(serect))
                        {
                            finalLoginType = LoginType.SdoSlide;
                        }
                        ArgumentException.ThrowIfNullOrEmpty(username, "一键滑动登录用户名");
                        break;

                    case LoginType.SdoQrCode:
                        break;
                }
            }
            catch (Exception ex)
            {
                if (ex is ArgumentException argEx)
                {
                    Log.Error(ex, "Failed to encrypt text");
                    _dialogService.Show(
                        $"{argEx.ParamName}不能为空",
                        "XIVLauncher Error", DialogButtons.OK, DialogIcon.Error);
                    return (null, action);
                }
                else
                {
                    throw;
                }
            }

            var loginResult = await TryLoginToGame(finalLoginType, loginType, username, serect, doingAutoLogin, action, loginCts).ConfigureAwait(false);

            if (loginResult == null)
                return (null, action);

            loginResult.Area = Area;
            loginResult.Areas = SdoAreas.ToArray();
            if (loginResult.State == Launcher.LoginState.NeedsPatchGame && action != AfterLoginAction.Repair)
            {
                // 如果需要打补丁且登陆异常，登陆异常状态会覆盖掉NeedsPatchGame，除非和国际服一样，登陆成功才能获取到补丁信息
                // 所以直接改成打完补丁再登陆一遍算了
                // 其实把补丁写到PendingPatches里面也行，通过PendingPatches是否为空来判定是否打补丁
                // 但是考虑到tgt的有效期也就十分钟(大概)
                // 网烂硬盘卡的人打完补丁，tgt也失效了，还得重新登陆
                // 所以还是打好补丁再登陆吧
                action = AfterLoginAction.UpdateOnly;
            }

            if (action != AfterLoginAction.UpdateOnly)
            {
                if (loginResult.State == Launcher.LoginState.Ok)
                {
                    var accountToSave = new XivAccount()
                    {
                        AutoLogin = doingAutoLogin,
                        // 标识优先用抓包/换票得到的 thridUserId(InputUserId); LoginBySid 复用时它为空, 沿用已存的
                        // LoginAccount 以保持账号标识稳定(SndaId 兜底)。LoginBySid 需要的真实 SndaId 单独存 SndaId。
                        LoginAccount = loginResult.OauthLogin.InputUserId ?? savedAccount?.LoginAccount ?? username,
                        SndaId = loginResult.OauthLogin.SndaId,
                    };

                    accountToSave.AccountType = loginType switch
                    {
                        LoginType.WeGameSid or LoginType.WeGameToken => XivAccountType.WeGame,
                        LoginType.SdoStatic or LoginType.SdoSlide or LoginType.SdoQrCode => XivAccountType.Sdo
                    };

                    accountToSave.AreaName = Area.AreaName;

                    // AutoLoginSessionKey 仅对 Sdo 帐号有效; WeGame 抓包帐号下次登录用保存的 token 重新刷新 session,
                    // 使用SID模式则用保存的 TestSID。
                    if (doingAutoLogin && accountToSave.AccountType == XivAccountType.Sdo)
                    {
                        accountToSave.AutoLoginSessionKey = await AccountManager.Encrypt(loginResult.OauthLogin.AutoLoginSessionKey).ConfigureAwait(false);
                        // keepLoginKey 与 autoLoginSessionKey 并存：优先用前者走 /authen/v2/fastInLogin 续期。
                        var savedKeepLoginKey = loginResult.OauthLogin.KeepLoginKey;
                        if (!string.IsNullOrEmpty(savedKeepLoginKey))
                            accountToSave.KeepLoginKey = await AccountManager.Encrypt(savedKeepLoginKey).ConfigureAwait(false);
                        if (finalLoginType == LoginType.SdoStatic)
                        {
                            accountToSave.Password = await AccountManager.Encrypt(serect).ConfigureAwait(false);
                        }
                    }
                    // WeGame 帐号: "保存密码"(doingAutoLogin) 勾选时同时保存 SID 与 token,
                    // 让"使用SID"开关可随时切换而无需重新抓包(复用判定见 Login 开头)。
                    if (accountToSave.AccountType == XivAccountType.WeGame && doingAutoLogin)
                    {
                        // 本次登录换出的 SessionId 即为可复用的 SID(LoginBySid / LoginByWeGameToken 均会给出)。
                        accountToSave.TestSID = await AccountManager.Encrypt(loginResult.OauthLogin.SessionId).ConfigureAwait(false);

                        if (finalLoginType == LoginType.WeGameSid)
                        {
                            // 复用已存 SID 登录, 本次没有抓到新 token, 保留原先保存的 token(可能为空)。
                            accountToSave.Password = savedAccount?.Password;
                        }
                        else
                        {
                            // 抓包 / 复用 token 登录: serect 即为 token。
                            accountToSave.Password = await AccountManager.Encrypt(serect).ConfigureAwait(false);
                        }
                    }
                    accountToSave.GenerateId();
                    AccountManager.AddAccount(accountToSave);
                    AccountManager.CurrentAccount = accountToSave;
                    // 抓包换票会以 thridUserId 新建账号, 清掉同 SndaId 的旧空壳(如迁移遗留的旧 WeGameSid)避免重复条目。
                    AccountManager.RemoveEmptyWeGameShells(accountToSave);
                    AccountManager.Save();
                }
            }

            Log.Information("[LR] {State} {NumPatches} {Playable}",
                        loginResult.State,
                        loginResult.PendingPatches?.Length,
                        loginResult.OauthLogin?.Playable);
            await AccountManager.CredProvider.ClearCache().ConfigureAwait(false);
            serect = null;

            return (loginResult, action);
        }

        private async Task<bool> CheckGateStatus()
        {
            return true;
#pragma warning disable CS0162
            GateStatus? gateStatus = null;

            try
            {
                gateStatus = await Launcher.GetGateStatus(_settings.Language.GetValueOrDefault(ClientLanguage.English)).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Could not obtain gate status");
            }

            if (gateStatus == null)
            {
                DialogBuilder.NewFrom(Loc.Localize("GateUnreachable", "The login servers could not be reached. This usually indicates that the game is under maintenance, or that your connection to the login servers is unstable.\n\nPlease try again later."))
                    .WithIcon(DialogIcon.Information)
                    .WithButtons(DialogButtons.OK)
                    .WithShowHelpLinks(true)
                    .WithCaption("XIVLauncher")
                    .Show(_dialogService);

                return false;
            }

            if (!gateStatus.Status)
            {
                var message = Loc.Localize("GateClosed", "The game is currently under maintenance. Please try again later or see official sources for more information.");

                if (gateStatus.Message != null)
                {
                    var gateMessage = gateStatus.Message.Aggregate("", (current, s) => current + s + "\n");

                    if (!string.IsNullOrEmpty(gateMessage))
                        message = gateMessage;
                }

                var builder = DialogBuilder.NewFrom(message)
                    .WithIcon(DialogIcon.Information)
                    .WithButtons(DialogButtons.OK)
                    .WithCaption("XIVLauncher");

                if (gateStatus.News != null && gateStatus.News.Count > 0)
                {
                    var description = gateStatus.News.Aggregate("", (current, s) => current + s + "\n");

                    if (!string.IsNullOrEmpty(description))
                        builder.WithDescription(description);
                }

                builder.Show(_dialogService);

                return false;
            }

            return true;
#pragma warning restore CS0162
        }

        private bool HandleBootCheck()
        {
            try
            {
                if (_settings.PatchPath is { Exists: false })
                {
                    _settings.PatchPath = null;
                }

                _settings.PatchPath ??= new DirectoryInfo(Path.Combine(Paths.RoamingPath, "patches"));
                return true;
            }
            catch (Exception ex)
            {
                DialogBuilder
                    .NewFrom(ex, nameof(HandleBootCheck))
                    .WithAppendText("\n\n")
                    .WithAppendText(Loc.Localize("BootPatchFailure", "Could not patch boot."))
                    .Show(_dialogService);
                _appLifetime.Exit(0);

                return false;
            }
        }

        /// <summary>
        /// staticLogin captcha (nextAction=8) handler handed to the Common layer. Shows the captcha
        /// image on the login card (reusing the QR image slot), waits for the user to type a code and
        /// press submit, then returns it. Cancelling the login (loginCts) unblocks this with null so
        /// the Common-layer retry loop stops.
        /// </summary>
        private async Task<string> SolveCaptchaAsync(byte[] image, CancellationToken cancellationToken)
        {
            var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            _captchaTcs = tcs;
            using var registration = cancellationToken.Register(() => tcs.TrySetResult(null));

            await RunOnUiThreadAsync(() =>
            {
                CaptchaCode = string.Empty;
                QrCodeBytes = image;
                LoginCardTransitionerIndex = (int)LoginCard.Captcha;
            }).ConfigureAwait(false);

            var code = await tcs.Task.ConfigureAwait(false);

            await RunOnUiThreadAsync(() =>
            {
                // Return to the spinner while the Common layer resubmits / finishes (unless cancelled).
                if (!string.IsNullOrEmpty(code) && LoginCardTransitionerIndex == (int)LoginCard.Captcha)
                    LoginCardTransitionerIndex = (int)LoginCard.Logining;
            }).ConfigureAwait(false);

            return code;
        }

        private async Task<Launcher.LoginResult> TryLoginToGame(
            LoginType type,
            LoginType fallbackLoginType,
            string username,
            string serect,
            bool autoLogin,
            AfterLoginAction action,
            CancellationTokenSource loginCts)
        {
            bool? loginStatus = null;

            try
            {
                var gamePath = _settings.GamePath;

                var checkResult = await Launcher.CheckGameUpdate(Area, gamePath, action == AfterLoginAction.Repair).ConfigureAwait(false);
                if (checkResult.State == Launcher.LoginState.NeedsPatchGame || action == AfterLoginAction.UpdateOnly)
                    return checkResult;

                if (type == LoginType.KeepLoginKeySession)
                {
                    try
                    {
                        return await Launcher.SdoAuth.LoginByKeepLoginKey(username, keepLoginKey: serect, null).ConfigureAwait(false);
                    }
                    catch (Exception e)
                    {
                        Log.Error("LoginByKeepLoginKey failed, fallback to {fallbackLoginType}:{ex}", fallbackLoginType, e);
                        type = fallbackLoginType;
                    }
                }

                if (type == LoginType.AutoLoginSession)
                {
                    try
                    {
                        return await Launcher.SdoAuth.LoginBySessionKey(username, autoLoginSessionKey: serect, null).ConfigureAwait(false);
                    }
                    catch (Exception e)
                    {
                        Log.Error("LoginBySessionKey failed, fallback to {fallbackLoginType}:{ex}", fallbackLoginType, e);
                        type = fallbackLoginType;
                    }
                }

                switch (type)
                {
                    case LoginType.SdoStatic:
                        return await Launcher.SdoAuth.LoginBySdoStatic(username, password: serect, null, image => SolveCaptchaAsync(image, loginCts.Token)).ConfigureAwait(false);

                    case LoginType.SdoSlide:
                        return await Launcher.SdoAuth.LoginBySlide(username, autoLogin, loginCts, (code) =>
                        {
                            Log.Information("叨鱼确认码:{Code}", code);
                            LoginMessage = $"确认码: {code}";
                        },
                        null
                        ).ConfigureAwait(false);

                    case LoginType.SdoQrCode:
                        return await Launcher.SdoAuth.LoginByScanQrCode(autoLogin, loginCts, (qrBytes) =>
                        {
                            QrCodeBytes = qrBytes;
                        },
                        null
                        ).ConfigureAwait(false);

                    case LoginType.WeGameToken:
                        return await Launcher.SdoAuth.LoginByWeGameToken(username, token: serect, autoLogin, null).ConfigureAwait(false);

                    case LoginType.WeGameSid:
                        return await Launcher.SdoAuth.LoginBySid(username, sid: serect).ConfigureAwait(false);

                    default:
                        throw new Exception($"Known LoginType:{type}");
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "StartGame failed... (LoginStatus={0})", loginStatus);

                var msgbox = new DialogBuilder()
                             .WithCaption(Loc.Localize("LoginNoOauthTitle", "Login issue"))
                             .WithIcon(DialogIcon.Error)
                             .WithShowHelpLinks(true)
                             .WithShowDiscordLink(true);

                if (ex is SdoLoginException sdoLoginEx)
                {
                    if (loginCts.IsCancellationRequested)
                    {
                        Log.Information("手动取消登录");
                        return null;
                    }
                    if (sdoLoginEx.RemoveAutoLoginSessionKey || sdoLoginEx.RemoveKeepLoginKey)
                    {
                        Log.Information("快速登录失败,清除登录凭据:{Username}", username);
                        var account = AccountManager.Accounts.First(x => x.UserName == username);
                        if (sdoLoginEx.RemoveAutoLoginSessionKey)
                            account.AutoLoginSessionKey = null;
                        if (sdoLoginEx.RemoveKeepLoginKey)
                            account.KeepLoginKey = null;
                        AccountManager.Save(account);
                    }

                    // WeGameToken: 若本次用的恰好是保存的 token, 服务端拒绝意味着它已失效;
                    // 清掉 Password, 下次登录跳过"保存的 token"分支自动重新抓包。
                    // 比对解密后的值, 避免自动抓包刚刚取到的 capUserId 命中别的账号时误清。
                    if (fallbackLoginType == LoginType.WeGameToken && !string.IsNullOrEmpty(username))
                    {
                        var wgAccount = AccountManager.Accounts
                                            .FirstOrDefault(x => x.UserName == username && x.AccountType == XivAccountType.WeGame);
                        if (wgAccount?.Password != null)
                        {
                            var savedToken = await AccountManager.Decrypt(wgAccount.Password).ConfigureAwait(false);
                            if (savedToken == serect)
                            {
                                Log.Information("WeGameToken 保存的 token 已失效, 清除以触发下次重新抓包: {Username}", username);
                                wgAccount.Password = null;
                                AccountManager.Save(wgAccount);
                            }
                        }
                    }

                    msgbox = new DialogBuilder()
                            .WithCaption($"{Loc.Localize("LoginNoOauthTitle", "Login issue")}: {sdoLoginEx.ErrorCode}")
                            .WithIcon(DialogIcon.Question)
                            .WithText(sdoLoginEx.Message);
                    msgbox.Show(_dialogService);
                    return null;
                }

                bool disableAutoLogin = false;

                var steamMaintenanceInfo = string.Empty;
                if (DateTime.UtcNow.DayOfWeek == DayOfWeek.Tuesday && DateTime.UtcNow.Hour >= 15 && DateTime.UtcNow.Hour < 24)
                {
                    steamMaintenanceInfo = Loc.Localize("SteamMaintenanceInfo",
                        "It's also possible that the Steam servers may be undergoing maintenance at the moment. Maintenance is scheduled every Tuesday and may take up to 20 minutes.\n\nPlease try again later.");
                }

                if (ex is IOException)
                {
                    msgbox
                        .WithText(Loc.Localize("LoginIoErrorSummary",
                            "Could not locate game data files."))
                        .WithAppendText("\n\n")
                        .WithAppendText(Loc.Localize("LoginIoErrorActionable",
                            "This may mean that the game path set in XIVLauncher isn't preset, e.g. on a disconnected drive or network storage. Please check the game path in the XIVLauncher settings."));
                }
                else if (ex is InvalidVersionFilesException)
                {
                    msgbox.WithTextFormatted(Loc.Localize("LoginInvalidVersionFiles",
                        "Version information could not be read from your game files.\n\nYou need to reinstall or repair the game files. Right click the login button in XIVLauncher, and choose \"Repair Game\"."), ex.Message);
                }
                else if (ex is SteamTicketNullException)
                {
                    var steamTicketWarning = Loc.Localize("LoginSteamNullTicket",
                                                          "Steam did not authenticate you. This is likely a temporary issue with Steam and you may just have to try again in a few minutes.\n\nIf the issue persists, please make sure that Steam is running and that you are logged in with the account tied to your SE ID.\nIf you play using the Free Trial, please check the \"Using Free Trial account\" checkbox in the \"Game Settings\" tab of the XIVLauncher settings.");

                    if (!string.IsNullOrEmpty(steamMaintenanceInfo))
                        steamTicketWarning += "\n\n" + steamMaintenanceInfo;

                    msgbox.WithText(steamTicketWarning);
                }
                else if (ex is SteamException)
                {
                    msgbox.WithTextFormatted(Loc.Localize("LoginSteamIssue",
                        "Could not authenticate with Steam. Please make sure that Steam is running and that you are logged in with the account tied to your SE ID.\nIf you play using the Free Trial, please check the \"Using Free Trial account\" checkbox in the \"Game Settings\" tab of the XIVLauncher settings.\n\nContext: {0}"), ex.Message);

                    if (ex.InnerException != null)
                        msgbox.WithAppendDescription(ex.InnerException.ToString());
                }
                else if (ex is SteamWrongAccountException wrongAccountException)
                {
                    var locMsg = Loc.Localize("LoginSteamWrongAccount",
                        "The account you are logging in to is not the one that is linked to the Steam account on your PC. You can only log in with the account tied to your SE ID while using this Steam account.\n\nPlease log into matching accounts. The account that is linked to Steam is \"{0}\" - make sure there are no typos.");
                    locMsg = string.Format(locMsg, wrongAccountException.ImposedUserName);

                    msgbox.WithText(locMsg);
                }
                else if (ex is SteamLinkNeededException)
                {
                    msgbox.WithText(Loc.Localize("LoginSteamLinkNeeded", "Before starting the game with this account, you need to link it to your Steam account with the official launcher.\nPlease link your accounts and try again. You can do so by clicking the \"Official Launcher\" button."))
                          .WithShowOfficialLauncher();
                }
                else if (ex is OauthLoginException oauthLoginException)
                {
                    disableAutoLogin = true;
                    LoginMessage = string.Empty;
                    if (string.IsNullOrWhiteSpace(oauthLoginException.OauthErrorMessage))
                    {
                        msgbox.WithText(Loc.Localize("LoginGenericError",
                            "Could not log into your SE account.\nPlease check your username and password."));
                    }
                    else
                    {
                        msgbox.WithText(oauthLoginException.OauthErrorMessage
                                                           .Replace("\\r\\n", "\n")
                                                           .Replace("\r\n", "\n"));
                    }
                }
                else if (ex is HttpRequestException || ex is TaskCanceledException || ex is WebException)
                {
                    msgbox.WithText(Loc.Localize("LoginWebExceptionContent",
                        "XIVLauncher could not establish a connection to the game servers.\n\nThis may be a temporary issue, or a problem with your internet connection. Please try again later."));
                }
                else if (ex is InvalidResponseException iex)
                {
                    Log.Error("Invalid response from server! Context: {Message}\n{Document}", ex.Message, iex.Document);

                    msgbox.WithText(Loc.Localize("LoginGenericServerIssue",
                        "The server has sent an invalid response. This is known to occur during outages or when servers are under heavy load.\nPlease wait a minute and try again, or try using the official launcher.\n\nYou can learn more about outages on the Lodestone."));
                }
                else
                {
                    disableAutoLogin = true;
                    msgbox.WithShowNewGitHubIssue(true)
                          .WithAppendDescription(ex.ToString())
                          .WithAppendSettingsDescription("Login")
                          .WithAppendText("\n\n")
                          .WithAppendText(Loc.Localize("CheckLoginInfoNotAdditionally",
                              "Please check your login information or try again."));
                }

                if (disableAutoLogin && _settings.AutologinEnabled)
                {
                    msgbox.WithAppendText(Loc.Localize("LoginNoOauthAutologinHint", "\n\nAuto-Login has been disabled."));
                    _settings.AutologinEnabled = false;
                }

                msgbox.Show(_dialogService);
                return null;
            }
        }
    }
}
