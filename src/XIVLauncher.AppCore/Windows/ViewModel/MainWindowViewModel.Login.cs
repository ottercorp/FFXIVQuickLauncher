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
using FfxivArgLauncher;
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

                await TryLoginAsync(SelectedLoginType?.LoginType ?? LoginType.SdoSlide, Username, Password, IsFastLogin, IsReadWegameInfo, action);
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
            bool readWeGameInfo,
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
                await Login(loginType, username, password, doingAutoLogin, readWeGameInfo, action, loginCts).ConfigureAwait(false);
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

        private async Task<LoginData> ReadWegameInfo(string username, string targetAreaId, CancellationToken cancellationToken)
        {
            try
            {
                _shellService.OpenUrl("wegame://StartFor=2000340");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Could not Launch WeGame");
            }

            var pidList = AppUtil.GetGameProcessIds();
            var argReader = new RemoteArgReader();
            try
            {
                await argReader.Start().ConfigureAwait(false);
            }
            catch (Win32Exception ex)
            {
                throw new Win32Exception($"{ex.Message}\n 请尝试手动打开{Path.Combine(AppContext.BaseDirectory, "XIVLauncher.ArgReader.exe")},如系统弹窗 Microsoft Defender SmartScreen 阻止了无法识别的应用启动。请选择仍要运行后，重新使用XIVLauncherCN。");
            }

            while (true)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    argReader.Stop(false);
                    return null;
                }

                try
                {
                    await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    argReader.Stop(false);
                    return null;
                }

                var newPidList = AppUtil.GetGameProcessIds().Except(pidList);
                LoginMessage = "请使用WeGame启动需要读取的FFXIV";
#if DEBUG
                newPidList = AppUtil.GetGameProcessIds();
#endif
                if (!newPidList.Any())
                    continue;

                var pid = newPidList.First();
                await argReader.OpenProcess(pid).ConfigureAwait(false);
                var data = await argReader.ReadArgs().ConfigureAwait(false);
#if DEBUG
                LoginMessage = "读取成功";
#endif
                argReader.Stop(true);
                return data;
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

        private async Task Login(
            LoginType loginType,
            string username,
            string inputPassword,
            bool doingAutoLogin,
            bool readWeGameInfo,
            AfterLoginAction action,
            CancellationTokenSource loginCts)
        {
            await Task.Run(() => ProblemCheck.RunCheck(_dialogService, _appLifetime)).ConfigureAwait(false);

            var bootRes = HandleBootCheck();

            if (!bootRes)
                return;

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
                    return;
                }
            }

            if (Area == null || Area.Areaid == "-1")
            {
                _dialogService.Show(
                    "未能获取到服务器列表,无法登陆",
                    "XIVLauncherCN", DialogButtons.OK, DialogIcon.Error);
                return;
            }

            if (Repository.Ffxiv.GetVer(_settings.GamePath) == Constants.BASE_GAME_VERSION &&
                _settings.UniqueIdCacheEnabled)
            {
                _dialogService.Show(
                    Loc.Localize("UidCacheInstallError",
                                 "You enabled the UID cache in the patcher settings.\nThis setting does not allow you to reinstall the game.\n\nIf you want to reinstall the game, please take care to disable it first."),
                    "XIVLauncher Error", DialogButtons.OK, DialogIcon.Error);

                return;
            }

            if (!doingAutoLogin) _settings.AutologinEnabled = IsAutoLogin;
            _settings.FastLogin = IsFastLogin;
            var finalLoginType = loginType;
            var serect = string.Empty;
            inputPassword = (inputPassword == PresudoPassword) ? string.Empty : inputPassword?.Trim();

            var accountType = loginType switch
            {
                LoginType.WeGameSid => XivAccountType.WeGameSid,
                LoginType.WeGameToken => XivAccountType.WeGame,
                LoginType.SdoStatic or LoginType.SdoSlide or LoginType.SdoQrCode => XivAccountType.Sdo
            };

            try
            {
                var savedAccount = AccountManager.Accounts.FirstOrDefault(x => x.UserName == username && x.AccountType == accountType);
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
                        DialogBuilder
                            .NewFrom("WeGameSid功能即将移除，请选择WeGameToken登录。\n如果确实需要继续使用WeGameSid登录，请去QQ频道中反馈。")
                            .WithIcon(DialogIcon.Warning)
                            .WithButtons(DialogButtons.OK)
                            .WithYesButtonText("确认")
                            .WithCaption("WeGame Token登录功能说明")
                            .Show(_dialogService);
                        if (!_settings.HasAgreeWeGameUsage.GetValueOrDefault(false))
                        {
                            var readWeGameUsageAsk = DialogBuilder
                                .NewFrom(
                                """
                        为保障您的账号安全，请在使用本功能前仔细阅读以下内容：
                        🔐 功能原理说明
                        本工具通过读取最终幻想14游戏中WeGame平台生成的会话密钥实现快速启动功能，不会对WeGame客户端进行任何修改，也不会获取您的WeGame账号密码等敏感信息。
                        ⚠️ 注意事项
                        会话密钥具有较长有效期，建议您：
                        定期通过WeGame官方客户端登录以刷新密钥
                        避免在公共/共享设备使用本功能
                        发现异常登录时立即通过WeGame重置密钥
                        本工具不会且无法主动更新会话密钥，密钥有效性完全依赖WeGame平台的生成机制

                        点击【确认使用】即表示您已理解：妥善保管设备安全是密钥有效性的最终保障，建议每30天通过官方客户端完整登录一次以保持最佳安全性
                        """)
                                .WithIcon(DialogIcon.Warning)
                                .WithButtons(DialogButtons.YesNo)
                                .WithYesButtonText("确认使用")
                                .WithCaption("WeGame SID登录功能说明")
                                .WithYesCountdown(15)
                                .Show(_dialogService);

                            if (readWeGameUsageAsk == DialogResult.No)
                            {
                                _settings.HasAgreeWeGameUsage = false;
                                return;
                            }
                            else
                            {
                                _settings.HasAgreeWeGameUsage = true;
                            }
                        }

                        doingAutoLogin = true;
                        if (!readWeGameInfo && savedAccount != null)
                        {
                            serect = await AccountManager.Decrypt(savedAccount.TestSID).ConfigureAwait(false);
                        }

                        readWeGameInfo = string.IsNullOrEmpty(username) || string.IsNullOrEmpty(serect);

                        if (readWeGameInfo)
                        {
                            var loginData = await ReadWegameInfo(username, Area.Areaid, loginCts.Token).ConfigureAwait(false);
                            if (loginData == null) return;
                            if (string.IsNullOrEmpty(loginData.SndaID) || string.IsNullOrEmpty(loginData.SessionId))
                            {
                                throw new Exception("获取WeGame登录信息失败");
                            }
                            username = loginData.SndaID;
                            serect = loginData.SessionId;
                            var areaId = loginData.Args.Where(x => x.Contains("AreaID=")).Select(x => x.Split('=')[1]).First();
                            Area = SdoAreas.FirstOrDefault(x => x.Areaid == areaId);
                        }
                        finalLoginType = LoginType.WeGameSid;
                        break;

                    case LoginType.WeGameToken:
                    {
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
                                .WithCaption("WeGame Token登录功能说明")
                                .WithYesCountdown(5)
                                .Show(_dialogService);

                            if (readWeGameUsageAsk == DialogResult.No)
                            {
                                _settings.HasAgreeWeGameUsage = false;
                                return;
                            }
                            else
                            {
                                _settings.HasAgreeWeGameUsage = true;
                            }
                        }

                        // WeGameToken 走自动抓包, GUI 已隐藏 token 输入框, 这里不再支持手填 token。
                        // 默认用保存的 token 走 LoginByWeGameToken 刷新出新的 session id;
                        // 勾选 "强制重新抓包"(GUI 上复用 ReadWeGameInfoCheckBox) 则跳过这步, 直接重抓。
                        // 注意: AutoLoginSessionKey 对 WeGameToken 登录方式无效, 不要回退到它。
                        if (!readWeGameInfo && savedAccount?.Password != null)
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

                        var sdologinDir = await EnsureWeGameLauncherPathAsync().ConfigureAwait(false);
                        if (sdologinDir == null) return;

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
                                if (!await TryElevatedCopyAsync(permEx, loginCts.Token).ConfigureAwait(false)) return;
                                // 复制完, 下个 while 循环重试 CaptureAsync
                            }
                            catch (WeGameCapturePipeBusyException)
                            {
                                _dialogService.Show(
                                    "命名管道 ApkalluCaller 已被另一个进程占用, 请确认是否同时启动了多个 XIVLauncherCN 后重试。",
                                    "WeGame 登录", DialogButtons.OK, DialogIcon.Warning);
                                return;
                            }
                            catch (Exception ex) when (loginCts.IsCancellationRequested)
                            {
                                Log.Information(ex, "手动取消 WeGame 登录抓取");
                                return;
                            }
                        }
                        break;
                    }

                    case LoginType.SdoSlide:
                        if (savedAccount != null && doingAutoLogin)
                        {
                            serect = await AccountManager.Decrypt(savedAccount.AutoLoginSessionKey).ConfigureAwait(false);
                            finalLoginType = LoginType.AutoLoginSession;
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
                    return;
                }
                else
                {
                    throw;
                }
            }

            var dcTraveler = new DcTraveler(string.Empty);
            var loginResult = await TryLoginToGame(finalLoginType, loginType, username, serect, doingAutoLogin, dcTraveler, action, loginCts).ConfigureAwait(false);

            if (loginResult == null)
                return;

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
                    _settings.EnableDcTravel = false;
                    if (_settings.EnableDcTravel && _settings.InGameAddonEnabled && loginType != LoginType.WeGameSid)
                    {
                        if (!_settings.HasAgreeDcTravelUsage.GetValueOrDefault(false))
                        {
                            var readDcTravelUsageAsk = DialogBuilder
                                .NewFrom(
                                """
                                请在使用本功能前仔细阅读以下内容：
                                🔐 功能原理说明
                                本功能通过模拟正常浏览器登录行为，登录官网超域传送页面，获取临时会话凭证（Cookie），模拟网页请求，从而进行超越传送/返回。
                                此过程仅在本地完成，不会上传您的凭据至任何第三方服务器（包括本工具开发者的服务器）。技术原理上和本启动器是相同的。         
                                ⚠️ 注意事项
                                本工具的操作不会超出官方超域传送网站的范畴，一切操作皆遵循用户行为。
                                但是由于程序的不稳定性和官方API的变更可能，因此存在传送失败的可能性。
                                如传送失败，请登录官方超域传送服务网站进行人工操作。一切角色状态和操作结果以官方网站为准。
                                在刷新切换大区过程中，若开启了本工具的自动登录功能，那么可能会因为自动登录而在叨鱼App中产生新的登录记录，这属于正常现象。
                                ⚠️ 声明:
                                本工具不会将Cookie写入本地硬盘或其他永久性存储设备。所有Cookie信息仅临时存储于内存中，并在程序关闭时自动注销Cookie。
                                使用本工具即表示您同意授权工具访问您的账号。请确保仅在可信任环境下使用，并使用手机叨鱼App开启相关安全设置。
                                尽管采取加密措施，Cookie 数据在传输过程中仍存在被拦截的理论风险。建议仅在安全网络环境和信任设备下使用本工具。
                        
                                点击【确认使用】即表示您已理解本内容以及盛趣《超域传送服务须知》并知晓当传送失败时应该怎么做。
                                """)
                            .WithIcon(DialogIcon.Warning)
                            .WithButtons(DialogButtons.YesNo)
                            .WithYesButtonText("确认使用")
                            .WithCaption("超域传送")
                            .WithYesCountdown(20)
                            .Show(_dialogService);
                            _settings.HasAgreeDcTravelUsage = (readDcTravelUsageAsk == DialogResult.Yes);
                        }
                    }

                    var accountToSave = new XivAccount()
                    {
                        AutoLogin = loginType == LoginType.WeGameSid || doingAutoLogin,
                        LoginAccount = loginResult.OauthLogin.InputUserId,
                        SndaId = loginResult.OauthLogin.SndaId,
                    };

                    accountToSave.AccountType = loginType switch
                    {
                        LoginType.WeGameSid => XivAccountType.WeGameSid,
                        LoginType.WeGameToken => XivAccountType.WeGame,
                        LoginType.SdoStatic or LoginType.SdoSlide or LoginType.SdoQrCode => XivAccountType.Sdo
                    };

                    accountToSave.AreaName = Area.AreaName;

                    // AutoLoginSessionKey 仅对 Sdo 帐号有效; WeGame 帐号下次登录用保存的 token 重新刷新 session,
                    // WeGameSid 用 TestSID。所以这里只给 Sdo 走 LoginBySessionKey 的快登/DcTravel 续期。
                    if (doingAutoLogin && accountToSave.AccountType == XivAccountType.Sdo)
                    {
                        accountToSave.AutoLoginSessionKey = await AccountManager.Encrypt(loginResult.OauthLogin.AutoLoginSessionKey).ConfigureAwait(false);
                        if (finalLoginType == LoginType.SdoStatic)
                        {
                            accountToSave.Password = await AccountManager.Encrypt(serect).ConfigureAwait(false);
                        }
                    }
                    if (accountToSave.AccountType == XivAccountType.WeGameSid)
                    {
                        accountToSave.TestSID = await AccountManager.Encrypt(serect).ConfigureAwait(false);
                    }
                    // WeGameToken: 跟 SdoStatic 一样, "保存密码"(doingAutoLogin) 勾选才把抓到的 token 落盘,
                    // 下次免抓包直接走 LoginByWeGameToken 复用。
                    if (accountToSave.AccountType == XivAccountType.WeGame && doingAutoLogin)
                    {
                        accountToSave.Password = await AccountManager.Encrypt(serect).ConfigureAwait(false);
                    }
                    accountToSave.GenerateId();
                    AccountManager.AddAccount(accountToSave);
                    AccountManager.CurrentAccount = accountToSave;
                    AccountManager.Save();
                }
            }

            Log.Information("[LR] {State} {NumPatches} {Playable}",
                        loginResult.State,
                        loginResult.PendingPatches?.Length,
                        loginResult.OauthLogin?.Playable);
            await AccountManager.CredProvider.ClearCache().ConfigureAwait(false);
            serect = null;

            bool shouldExitLauncher;
            try
            {
                shouldExitLauncher = await TryProcessLoginResult(loginResult, false, action).ConfigureAwait(false);
            }
            finally
            {
            }

            if (shouldExitLauncher && (_settings.ExitLauncherAfterGameExit ?? true))
                _appLifetime.Exit(0);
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

        private async Task<Launcher.LoginResult> TryLoginToGame(
            LoginType type,
            LoginType fallbackLoginType,
            string username,
            string serect,
            bool autoLogin,
            DcTraveler dcTraveler,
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

                if (type == LoginType.AutoLoginSession)
                {
                    try
                    {
                        return await Launcher.LoginBySessionKey(username, autoLoginSessionKey: serect, dcTraveler).ConfigureAwait(false);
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
                        return await Launcher.LoginBySdoStatic(username, password: serect, dcTraveler).ConfigureAwait(false);

                    case LoginType.SdoSlide:
                        return await Launcher.LoginBySlide(username, autoLogin, loginCts, (code) =>
                        {
                            Log.Information("叨鱼确认码:{Code}", code);
                            LoginMessage = $"确认码: {code}";
                        },
                        dcTraveler
                        ).ConfigureAwait(false);

                    case LoginType.SdoQrCode:
                        return await Launcher.LoginByScanQrCode(autoLogin, loginCts, (qrBytes) =>
                        {
                            QrCodeBytes = qrBytes;
                        },
                        dcTraveler
                        ).ConfigureAwait(false);

                    case LoginType.WeGameToken:
                        return await Launcher.LoginByWeGameToken(username, token: serect, autoLogin, dcTraveler).ConfigureAwait(false);

                    case LoginType.WeGameSid:
                        return await Launcher.LoginBySid(username, sid: serect).ConfigureAwait(false);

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
                    if (sdoLoginEx.RemoveAutoLoginSessionKey)
                    {
                        Log.Information("快速登录失败,清除SessionKey:{Username}", username);
                        var account = AccountManager.Accounts.First(x => x.UserName == username);
                        account.AutoLoginSessionKey = null;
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
