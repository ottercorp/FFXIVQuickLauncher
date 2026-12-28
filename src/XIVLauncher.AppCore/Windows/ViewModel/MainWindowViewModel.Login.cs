using System;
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
using XIVLauncher.Common.PlatformAbstractions;
using XIVLauncher.Common.Util;
using XIVLauncher.Game;
using XIVLauncher.Services;
using XIVLauncher.Settings;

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

                if (action == AfterLoginAction.Repair && IsGameOpen())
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

        private async Task<bool> PrepareGameRuntimeAsync(CancellationTokenSource loginCts = null)
        {
            var runtime = AppServices.Platform.GameRuntime;
            if (runtime == null)
                return true;

            var cts = loginCts ?? ResetLoginCts();
            var wasScanning = LoginCardTransitionerIndex == (int)LoginCard.ScanQrCode;
            try
            {
                void Report(string message) => _dispatcher.Invoke(() =>
                {
                    if (wasScanning)
                        LoginCardTransitionerIndex = (int)LoginCard.Logining;
                    LoginMessage = message;
                });

                runtime.ConfigureMacDxmt(new MacDxmtOptions(
                    _settings.MacMetalFxSpatialEnabled ?? false,
                    _settings.MacMetalFxSpatialUpscaleFactor ?? 2.0,
                    _settings.MacDxmtMaxFrameRate ?? 0,
                    _settings.MacRetinaMode, _settings.MacMetalHud ?? false, _settings.MacMSync ?? true));
                await runtime.PrepareAsync(_settings.CompatibilityToolPath, _settings.GamePath,
                    Report, cts.Token).ConfigureAwait(false);
                return !cts.IsCancellationRequested;
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to prepare game runtime");
                _dialogService.Show(ex.Message, "游戏运行环境", DialogButtons.OK, DialogIcon.Error);
                return false;
            }
            finally
            {
                await RunOnUiThreadAsync(() =>
                {
                    LoginMessage = string.Empty;
                    if (wasScanning && !cts.IsCancellationRequested)
                        LoginCardTransitionerIndex = (int)LoginCard.ScanQrCode;
                    if (loginCts == null)
                        DisposeLoginCts();
                }).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// 判断已存账号是否具备现代模式可静默自动登录的凭据。
        /// </summary>
        public static bool CanModernSilentAutoSignIn(ILauncherSettingsV3 settings, XivAccount account)
        {
            if (settings == null || account == null)
                return false;

            return account.AccountType switch
            {
                XivAccountType.WeGame =>
                    ((settings.UseWeGameSid ?? false) && !string.IsNullOrEmpty(account.TestSID))
                    || !string.IsNullOrEmpty(account.Password),
                XivAccountType.Sdo =>
                    !string.IsNullOrEmpty(account.KeepLoginKey)
                    || !string.IsNullOrEmpty(account.AutoLoginSessionKey)
                    || !string.IsNullOrEmpty(account.Password),
                _ => false,
            };
        }

        private bool CanModernSilentAutoSignIn(XivAccount account) => CanModernSilentAutoSignIn(_settings, account);

        private static bool IsEnvNoAutoLogin()
        {
            return bool.TryParse(Environment.GetEnvironmentVariable("XL_NOAUTOLOGIN"), out var parsed) && parsed;
        }

        private static bool IsAutoLoginDisabledGlobally()
        {
            return LauncherAppState.GlobalIsDisableAutologin || IsEnvNoAutoLogin();
        }

        private static string NormalizeGamePathForCheck(DirectoryInfo gamePath)
        {
            if (gamePath == null || string.IsNullOrWhiteSpace(gamePath.FullName))
                return null;

            try
            {
                return Path.GetFullPath(gamePath.FullName)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch
            {
                return gamePath.FullName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
        }

        private bool IsModernUpdateCheckedForCurrentTarget()
        {
            if (string.IsNullOrEmpty(_modernCheckedGamePath) || string.IsNullOrEmpty(_modernCheckedAreaId))
                return false;

            var currentGamePath = NormalizeGamePathForCheck(_settings.GamePath);
            var currentAreaId = Area?.Areaid;
            if (string.IsNullOrEmpty(currentGamePath) || string.IsNullOrEmpty(currentAreaId) || currentAreaId == "-1")
                return false;

            return string.Equals(_modernCheckedGamePath, currentGamePath, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                && string.Equals(_modernCheckedAreaId, currentAreaId, StringComparison.Ordinal);
        }

        private void MarkModernUpdateCheckedForCurrentTarget()
        {
            var currentGamePath = NormalizeGamePathForCheck(_settings.GamePath);
            var currentAreaId = Area?.Areaid;
            if (string.IsNullOrEmpty(currentGamePath) || string.IsNullOrEmpty(currentAreaId) || currentAreaId == "-1")
            {
                ClearModernUpdateCheckedState();
                return;
            }

            _modernCheckedGamePath = currentGamePath;
            _modernCheckedAreaId = currentAreaId;
        }

        private void ClearModernUpdateCheckedState()
        {
            _modernCheckedGamePath = null;
            _modernCheckedAreaId = null;
        }

        /// <summary>
        /// 按现代会话绑定的账号标识精确查找已存账号；若账号已被删除或身份不匹配则返回 null，绝不回退到其他账号。
        /// </summary>
        private XivAccount ResolvePinnedModernAccount(string expectedAccountId, string expectedSndaId)
        {
            if (AccountManager?.Accounts == null)
                return null;

            XivAccount matched = null;
            if (!string.IsNullOrEmpty(expectedAccountId))
            {
                matched = AccountManager.Accounts.FirstOrDefault(
                    a => string.Equals(a.Id, expectedAccountId, StringComparison.Ordinal));
            }
            else if (!string.IsNullOrEmpty(expectedSndaId))
            {
                matched = AccountManager.Accounts.FirstOrDefault(
                    a => string.Equals(a.SndaId, expectedSndaId, StringComparison.Ordinal));
            }

            if (matched == null)
                return null;

            if (!string.IsNullOrEmpty(expectedSndaId)
                && !string.IsNullOrEmpty(matched.SndaId)
                && !string.Equals(matched.SndaId, expectedSndaId, StringComparison.Ordinal))
            {
                return null;
            }

            return matched;
        }

        /// <summary>
        /// 判断本次启动或切换风格后是否应在现代模式下自动登录并直接进入最终大厅阶段。
        /// </summary>
        public static bool ShouldModernAutoSignIn(ILauncherSettingsV3 settings, XivAccount savedAccount)
        {
            if (settings == null || IsAutoLoginDisabledGlobally())
                return false;

            if (settings.ModernAutoSignIn == false || savedAccount?.AutoLogin != true)
                return false;

            return CanModernSilentAutoSignIn(settings, savedAccount);
        }

        private bool ShouldModernAutoSignIn(XivAccount savedAccount) => ShouldModernAutoSignIn(_settings, savedAccount);

        private string BuildModernAccountSummary(Launcher.LoginResult loginResult, XivAccount authenticatedAccount, string fallbackUsername)
        {
            var accountName = authenticatedAccount?.DisplayName;
            if (string.IsNullOrWhiteSpace(accountName))
                accountName = !string.IsNullOrWhiteSpace(fallbackUsername) ? fallbackUsername : loginResult?.OauthLogin?.SndaId;

            var areaName = loginResult?.Area?.AreaName ?? Area?.AreaName;
            return string.IsNullOrWhiteSpace(areaName)
                ? accountName ?? string.Empty
                : string.IsNullOrWhiteSpace(accountName)
                    ? areaName
                    : $"{accountName} · {areaName}";
        }

        private async Task<bool> ApplyModernSignedInStateAsync(
            Launcher.LoginResult loginResult,
            XivAccount authenticatedAccount,
            string fallbackUsername,
            bool updateChecked,
            CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
                return false;

            var summary = BuildModernAccountSummary(loginResult, authenticatedAccount, fallbackUsername);
            var accountId = authenticatedAccount?.Id;
            var sndaId = !string.IsNullOrWhiteSpace(loginResult?.OauthLogin?.SndaId)
                ? loginResult.OauthLogin.SndaId
                : authenticatedAccount?.SndaId;
            var avatarAccountKey = RisingStonesAvatarClient.GetAccountKey(accountId, sndaId);
            var cachedAvatar = _risingStonesAvatar.LoadCachedAvatar(avatarAccountKey);

            var applied = false;
            ModernWebSessionSnapshot avatarSnapshot = default;
            await RunOnUiThreadAsync(() =>
            {
                if (cancellationToken.IsCancellationRequested || _isWindowClosed)
                    return;

                BeginNewModernSession();
                _suspendedModernSession = null;
                IsModernAddingAccount = false;
                _modernLoginResult = loginResult;
                _modernLoginObtainedAtUtc = DateTime.UtcNow;
                _modernAccountId = accountId;
                _modernAccountSndaId = sndaId;
                if (updateChecked)
                    MarkModernUpdateCheckedForCurrentTarget();
                else
                    ClearModernUpdateCheckedState();
                ModernLoggedInAccountSummary = summary;
                ModernAccountAvatarBytes = cachedAvatar;
                IsModernLoggedIn = true;
                avatarSnapshot = CaptureModernWebSessionSnapshot();
                applied = true;
            }).ConfigureAwait(false);

            if (applied)
                StartModernAvatarRefresh(loginResult?.OauthLogin, avatarAccountKey, avatarSnapshot);

            return applied;
        }

        private void StartModernAvatarRefresh(
            Launcher.OauthLoginResult oauth,
            string accountKey,
            ModernWebSessionSnapshot sessionSnapshot)
        {
            if (oauth == null
                || string.IsNullOrWhiteSpace(oauth.Tgt)
                || string.IsNullOrWhiteSpace(oauth.Guid)
                || string.IsNullOrWhiteSpace(accountKey))
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(sessionSnapshot.CancellationToken);
                    timeoutCts.CancelAfter(TimeSpan.FromSeconds(20));

                    var avatarBytes = await _risingStonesAvatar
                        .RefreshAvatarAsync(Launcher.SdoAuth, oauth.Tgt, oauth.Guid, accountKey, timeoutCts.Token)
                        .ConfigureAwait(false);
                    if (avatarBytes == null || avatarBytes.Length == 0 || !IsModernSessionCurrent(sessionSnapshot))
                        return;

                    await RunOnUiThreadAsync(() =>
                    {
                        if (!IsModernSessionCurrent(sessionSnapshot))
                            return;

                        var matchesAccount = string.IsNullOrEmpty(sessionSnapshot.PinnedAccountId)
                            ? string.IsNullOrEmpty(sessionSnapshot.PinnedSndaId)
                              || string.Equals(_modernAccountSndaId, sessionSnapshot.PinnedSndaId, StringComparison.Ordinal)
                            : string.Equals(_modernAccountId, sessionSnapshot.PinnedAccountId, StringComparison.Ordinal);

                        if (matchesAccount)
                            ModernAccountAvatarBytes = avatarBytes;
                    }).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    Log.Warning("刷新石之家头像失败: {Error}", ex.Message);
                }
            });
        }

        /// <summary>
        /// 在已打开的现代模式窗口中执行自动登录（例如从传统模式切换为现代模式时）。
        /// </summary>
        private async Task TryModernAutoSignInAsync(XivAccount savedAccount)
        {
            if (savedAccount == null || IsLoggingIn || IsLaunchingGame || IsModernLoggedIn)
                return;

            CancellationTokenSource loginCts = null;
            var started = false;

            await RunOnUiThreadAsync(() =>
            {
                if (IsLoggingIn || IsLaunchingGame || IsModernLoggedIn)
                    return;

                LoginMessage = string.Empty;
                IsLoadingDialogCancelVisible = false;
                IsEnabled = false;
                SwitchCard(LoginCard.Logining);
                loginCts = ResetLoginCts();
                IsLoggingIn = true;
                started = true;
            }).ConfigureAwait(false);

            if (!started)
                return;

            try
            {
                await RunModernAutoSignInCoreAsync(savedAccount, loginCts).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "现代模式自动登录异常，已回退到登录界面");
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

        private async Task<bool> RunModernAutoSignInCoreAsync(XivAccount savedAccount, CancellationTokenSource loginCts)
        {
            if (savedAccount == null || loginCts == null || loginCts.IsCancellationRequested)
                return false;

            if (Area == null || Area.Areaid == "-1")
            {
                Log.Warning("现代模式自动登录跳过：服务器列表未就绪");
                return false;
            }

            var loginResult = await AuthenticateModernSilentAsync(savedAccount, loginCts, allowCaptcha: true).ConfigureAwait(false);
            if (loginCts.IsCancellationRequested || loginResult == null || loginResult.State != Launcher.LoginState.Ok)
                return false;

            if (!await ApplyModernSignedInStateAsync(loginResult, savedAccount, savedAccount.UserName, updateChecked: false, loginCts.Token).ConfigureAwait(false))
                return false;

            _settings.ModernAutoSignIn = true;
            Log.Information("现代模式自动登录成功，已直接进入最终大厅阶段");
            return true;
        }

        /// <summary>
        /// 现代模式静默认证：仅使用本地已保存凭据换取最新会话，不触发手机滑动推送、扫码或 WeGame 抓包。
        /// </summary>
        private async Task<Launcher.LoginResult> AuthenticateModernSilentAsync(
            XivAccount account,
            CancellationTokenSource loginCts,
            bool allowCaptcha)
        {
            if (account == null || loginCts == null || loginCts.IsCancellationRequested)
                return null;

            await AccountManager.EnsureCredProviderInitializedAsync().ConfigureAwait(false);

            Launcher.LoginResult loginResult = account.AccountType switch
            {
                XivAccountType.WeGame => await AuthenticateWeGameSilentAsync(account, loginCts).ConfigureAwait(false),
                XivAccountType.Sdo => await AuthenticateSdoSilentAsync(account, loginCts, allowCaptcha).ConfigureAwait(false),
                _ => null,
            };

            if (loginCts.IsCancellationRequested || loginResult == null || loginResult.State != Launcher.LoginState.Ok)
                return null;

            loginResult.Area = Area;
            loginResult.Areas = SdoAreas.ToArray();

            await PersistSilentLoginAccountAsync(account, loginResult).ConfigureAwait(false);

            if (AccountManager.CredProvider != null)
            {
                await AccountManager.CredProvider.ClearCache().ConfigureAwait(false);
            }

            if (loginCts.IsCancellationRequested)
                return null;

            return loginResult;
        }

        private async Task<Launcher.LoginResult> AuthenticateSdoSilentAsync(
            XivAccount account,
            CancellationTokenSource loginCts,
            bool allowCaptcha)
        {
            // 1) 优先尝试 KeepLoginKey 免密续期
            if (!string.IsNullOrEmpty(account.KeepLoginKey) && !loginCts.IsCancellationRequested)
            {
                var keepLoginKey = await AccountManager.Decrypt(account.KeepLoginKey).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(keepLoginKey))
                {
                    try
                    {
                        return await Launcher.SdoAuth.LoginByKeepLoginKey(account.UserName, keepLoginKey, null).ConfigureAwait(false);
                    }
                    catch (SdoLoginException sdoEx)
                    {
                        if (loginCts.IsCancellationRequested)
                            return null;

                        Log.Warning(sdoEx, "现代模式静默登录(KeepLoginKey)失败: {Code}", sdoEx.ErrorCode);
                        if (sdoEx.RemoveKeepLoginKey)
                        {
                            account.KeepLoginKey = null;
                            AccountManager.Save(account);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warning(ex, "现代模式静默登录(KeepLoginKey)发生网络或系统异常");
                        return null;
                    }
                }
            }

            // 2) 回退尝试 AutoLoginSessionKey 快速登录
            if (!string.IsNullOrEmpty(account.AutoLoginSessionKey) && !loginCts.IsCancellationRequested)
            {
                var sessionKey = await AccountManager.Decrypt(account.AutoLoginSessionKey).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(sessionKey))
                {
                    try
                    {
                        return await Launcher.SdoAuth.LoginBySessionKey(account.UserName, sessionKey, null).ConfigureAwait(false);
                    }
                    catch (SdoLoginException sdoEx)
                    {
                        if (loginCts.IsCancellationRequested)
                            return null;

                        Log.Warning(sdoEx, "现代模式静默登录(AutoLoginSessionKey)失败: {Code}", sdoEx.ErrorCode);
                        if (sdoEx.RemoveAutoLoginSessionKey)
                        {
                            account.AutoLoginSessionKey = null;
                            AccountManager.Save(account);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warning(ex, "现代模式静默登录(AutoLoginSessionKey)发生网络或系统异常");
                        return null;
                    }
                }
            }

            // 3) 若保存了静态密码则使用账密登录（仅在登录页可见时允许弹出图形验证码）
            if (!string.IsNullOrEmpty(account.Password) && !loginCts.IsCancellationRequested)
            {
                var password = await AccountManager.Decrypt(account.Password).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(password))
                {
                    Func<byte[], Task<string>> captchaSolver = allowCaptcha
                        ? image => SolveCaptchaAsync(image, loginCts.Token)
                        : null;

                    try
                    {
                        return await Launcher.SdoAuth.LoginBySdoStatic(account.UserName, password, null, captchaSolver).ConfigureAwait(false);
                    }
                    catch (SdoLoginException sdoEx)
                    {
                        if (loginCts.IsCancellationRequested)
                            return null;

                        Log.Warning(sdoEx, "现代模式静默登录(静态密码)失败: {Code}", sdoEx.ErrorCode);
                        return null;
                    }
                    catch (Exception ex)
                    {
                        Log.Warning(ex, "现代模式静默登录(静态密码)发生网络或系统异常");
                        return null;
                    }
                }
            }

            return null;
        }

        private async Task<Launcher.LoginResult> AuthenticateWeGameSilentAsync(
            XivAccount account,
            CancellationTokenSource loginCts)
        {
            var useSid = _settings.UseWeGameSid ?? false;

            // 1) 使用SID 且已保存 SID：直接复用，无需联网换票
            if (useSid && !string.IsNullOrEmpty(account.TestSID) && !loginCts.IsCancellationRequested)
            {
                var sid = await AccountManager.Decrypt(account.TestSID).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(sid))
                {
                    var sndaId = !string.IsNullOrEmpty(account.SndaId) ? account.SndaId : account.UserName;
                    return await Launcher.SdoAuth.LoginBySid(sndaId, sid).ConfigureAwait(false);
                }
            }

            // 2) 使用已保存的 WeGame token 刷新会话
            if (!string.IsNullOrEmpty(account.Password) && !loginCts.IsCancellationRequested)
            {
                var token = await AccountManager.Decrypt(account.Password).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(token))
                {
                    var loginUser = !string.IsNullOrEmpty(account.LoginAccount) ? account.LoginAccount : account.UserName;
                    try
                    {
                        return await Launcher.SdoAuth.LoginByWeGameToken(loginUser, token, autoLogin: true, null).ConfigureAwait(false);
                    }
                    catch (SdoLoginException sdoEx)
                    {
                        if (loginCts.IsCancellationRequested)
                            return null;

                        // 仅在通行证服务端明确拒绝 token 时清理；主备域名全挂等临时故障保留已存 token
                        if (sdoEx.RemoveWeGameToken)
                        {
                            Log.Warning(sdoEx, "现代模式静默登录(WeGameToken)失败，清除已失效 token: {Code}", sdoEx.ErrorCode);
                            account.Password = null;
                            AccountManager.Save(account);
                        }
                        else
                        {
                            Log.Warning(sdoEx, "现代模式静默登录(WeGameToken)因临时错误失败，保留已存 token: {Code}", sdoEx.ErrorCode);
                        }
                        return null;
                    }
                    catch (Exception ex)
                    {
                        Log.Warning(ex, "现代模式静默登录(WeGameToken)发生网络或系统异常");
                        return null;
                    }
                }
            }

            return null;
        }

        private async Task PersistSilentLoginAccountAsync(XivAccount account, Launcher.LoginResult loginResult)
        {
            if (account == null || loginResult?.OauthLogin == null)
                return;

            var oauth = loginResult.OauthLogin;
            if (!string.IsNullOrEmpty(oauth.SndaId))
                account.SndaId = oauth.SndaId;

            if (Area != null && Area.Areaid != "-1")
                account.AreaName = Area.AreaName;

            if (account.AccountType == XivAccountType.Sdo)
            {
                if (oauth.LoginType == LoginType.KeepLoginKeySession && !string.IsNullOrEmpty(oauth.KeepLoginKey))
                {
                    account.KeepLoginKey = await AccountManager.Encrypt(oauth.KeepLoginKey).ConfigureAwait(false);
                }
                else if (oauth.LoginType == LoginType.AutoLoginSession && !string.IsNullOrEmpty(oauth.AutoLoginSessionKey))
                {
                    account.AutoLoginSessionKey = await AccountManager.Encrypt(oauth.AutoLoginSessionKey).ConfigureAwait(false);
                }
            }
            else if (account.AccountType == XivAccountType.WeGame)
            {
                if (oauth.LoginType != LoginType.WeGameSid && !string.IsNullOrEmpty(oauth.SessionId))
                {
                    account.TestSID = await AccountManager.Encrypt(oauth.SessionId).ConfigureAwait(false);
                }
            }

            AccountManager.CurrentAccount = account;
            AccountManager.Save(account);
        }

        /// <summary>
        /// 执行登录/启动前的环境检查、引导版本熔断校验及 UID 缓存冲突校验。
        /// </summary>
        private async Task<bool> CheckPreLaunchGatesAsync()
        {
            await Task.Run(() => ProblemCheck.RunCheck(_dialogService, _appLifetime)).ConfigureAwait(false);

            if (!HandleBootCheck())
                return false;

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
                    return false;
                }
            }

            if (Repository.Ffxiv.GetVer(_settings.GamePath) == Constants.BASE_GAME_VERSION &&
                _settings.UniqueIdCacheEnabled)
            {
                _dialogService.Show(
                    Loc.Localize("UidCacheInstallError",
                                 "You enabled the UID cache in the patcher settings.\nThis setting does not allow you to reinstall the game.\n\nIf you want to reinstall the game, please take care to disable it first."),
                    "XIVLauncher Error", DialogButtons.OK, DialogIcon.Error);

                return false;
            }

            return true;
        }

        private readonly record struct ModernWebSessionSnapshot(
            bool IsWindowClosed,
            bool IsLoggedIn,
            long SessionVersion,
            Launcher.OauthLoginResult CachedOauth,
            string PinnedAccountId,
            string PinnedSndaId,
            CancellationToken CancellationToken);

        private ModernWebSessionSnapshot CaptureModernWebSessionSnapshot()
        {
            long sessionVersion;
            CancellationToken sessionToken;
            lock (_modernSessionLock)
            {
                sessionVersion = _modernSessionVersion;
                sessionToken = _modernSessionCts?.Token ?? CancellationToken.None;
            }

            return new ModernWebSessionSnapshot(
                _isWindowClosed,
                IsModernLoggedIn,
                sessionVersion,
                _modernLoginResult?.OauthLogin,
                _modernAccountId,
                _modernAccountSndaId,
                sessionToken);
        }

        private bool IsModernSessionCurrent(ModernWebSessionSnapshot snapshot)
        {
            if (_isWindowClosed || !IsModernLoggedIn || snapshot.CancellationToken.IsCancellationRequested)
                return false;

            lock (_modernSessionLock)
            {
                return _modernSessionVersion == snapshot.SessionVersion;
            }
        }

        private bool CanOpenCapturedWebLink(ModernWebSessionSnapshot snapshot)
        {
            if (_isWindowClosed)
                return false;

            return !snapshot.IsLoggedIn || IsModernSessionCurrent(snapshot);
        }

        /// <summary>
        /// 在外部浏览器中打开现代模式顶栏或当前活动链接。
        /// 仅对 HTTPS 盛趣域名（https://*.sdo.com）按目标站点对应的 appId（充值中心=211、道具商城=6666、活动页=100001900 等）
        /// 签发一次性 ticket 并附加至 URL 查询参数中；HTTP 链接或非盛趣链接直接打开原地址。
        /// 若在取票期间用户退出登录、切换账号或关闭窗口，则取消本次跳转，避免使用旧账号票据打开网页。
        /// </summary>
        private async Task OpenSdoWebLinkAsync(string url, int? explicitAppId = null)
        {
            if (string.IsNullOrWhiteSpace(url))
                return;

            var finalUrl = url.Trim();

            ModernWebSessionSnapshot sessionSnapshot = default;
            await RunOnUiThreadAsync(() =>
            {
                sessionSnapshot = CaptureModernWebSessionSnapshot();
            }).ConfigureAwait(false);

            if (sessionSnapshot.IsWindowClosed)
                return;

            if (sessionSnapshot.IsLoggedIn && SdoWebUrlHelper.ShouldAttachSdoTicket(finalUrl))
            {
                try
                {
                    var appId = SdoWebUrlHelper.ResolveWebAppId(finalUrl, explicitAppId);
                    var ticket = await AcquireSdoWebTicketAsync(finalUrl, appId, sessionSnapshot).ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(ticket))
                    {
                        finalUrl = SdoWebUrlHelper.AppendTicketQueryParam(finalUrl, ticket);
                    }
                }
                catch (OperationCanceledException) when (sessionSnapshot.CancellationToken.IsCancellationRequested)
                {
                    Log.Information("登录会话已失效，取消打开盛趣免登链接: {Url}", url);
                    return;
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "获取盛趣网页免登 ticket 失败，将直接打开原始链接: {Url}", url);
                }
            }

            // 在 UI 线程再次核对点击时的登录会话，防止退出或切换账号后仍用旧会话打开外部浏览器
            await RunOnUiThreadAsync(() =>
            {
                if (!CanOpenCapturedWebLink(sessionSnapshot))
                {
                    Log.Information("登录会话已失效，取消打开外部链接: {Url}", url);
                    return;
                }

                _shellService.OpenUrl(finalUrl);
            }).ConfigureAwait(false);
        }

        private async Task<string> AcquireSdoWebTicketAsync(
            string serviceUrl,
            int appId,
            ModernWebSessionSnapshot sessionSnapshot)
        {
            if (sessionSnapshot.CancellationToken.IsCancellationRequested)
                return null;

            var cachedOauth = sessionSnapshot.CachedOauth;
            if (cachedOauth != null && !string.IsNullOrEmpty(cachedOauth.Tgt) && !string.IsNullOrEmpty(cachedOauth.Guid))
            {
                try
                {
                    return await Launcher.SdoAuth
                        .GetWebServiceTicketAsync(cachedOauth.Tgt, cachedOauth.Guid, serviceUrl, appId, sessionSnapshot.CancellationToken)
                        .ConfigureAwait(false);
                }
                catch (SdoLoginException ex) when (ex.ErrorCode == -10515004)
                {
                    // 登录态过期（与 DcTraveler.RefreshGameSessionId 一致），尝试静默续期后重试一次
                    Log.Information("通行证 tgt 已过期，尝试静默刷新以重新签发网页免登 ticket");
                }
            }

            if (sessionSnapshot.CancellationToken.IsCancellationRequested)
                return null;

            var pinnedAccountId = sessionSnapshot.PinnedAccountId;
            var pinnedSndaId = sessionSnapshot.PinnedSndaId;
            var pinnedAccount = ResolvePinnedModernAccount(pinnedAccountId, pinnedSndaId);
            if (pinnedAccount == null || !CanModernSilentAutoSignIn(pinnedAccount))
                return null;

            using var refreshCts = CancellationTokenSource.CreateLinkedTokenSource(sessionSnapshot.CancellationToken);
            refreshCts.CancelAfter(TimeSpan.FromSeconds(10));

            var refreshed = await AuthenticateModernSilentAsync(pinnedAccount, refreshCts, allowCaptcha: false).ConfigureAwait(false);
            if (sessionSnapshot.CancellationToken.IsCancellationRequested)
                return null;

            var refreshedOauth = refreshed?.OauthLogin;
            if (refreshed == null || refreshed.State != Launcher.LoginState.Ok || refreshedOauth == null)
                return null;

            if (!string.IsNullOrEmpty(pinnedSndaId)
                && !string.IsNullOrEmpty(refreshedOauth.SndaId)
                && !string.Equals(refreshedOauth.SndaId, pinnedSndaId, StringComparison.Ordinal))
            {
                return null;
            }

            var sessionStillValid = false;
            await RunOnUiThreadAsync(() =>
            {
                if (IsModernSessionCurrent(sessionSnapshot)
                    && string.Equals(_modernAccountId, pinnedAccountId, StringComparison.Ordinal))
                {
                    _modernLoginResult = refreshed;
                    _modernLoginObtainedAtUtc = DateTime.UtcNow;
                    sessionStillValid = true;
                }
            }).ConfigureAwait(false);

            if (!sessionStillValid || string.IsNullOrEmpty(refreshedOauth.Tgt) || string.IsNullOrEmpty(refreshedOauth.Guid))
                return null;

            return await Launcher.SdoAuth
                .GetWebServiceTicketAsync(refreshedOauth.Tgt, refreshedOauth.Guid, serviceUrl, appId, sessionSnapshot.CancellationToken)
                .ConfigureAwait(false);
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
                var (loginResult, effectiveAction, authenticatedAccount) = await AuthenticateAndSaveAccountAsync(
                    loginType,
                    username,
                    password,
                    doingAutoLogin,
                    AfterLoginAction.SignInOnly,
                    loginCts).ConfigureAwait(false);

                if (loginCts.IsCancellationRequested || loginResult == null)
                    return;

                if (loginResult.State == Launcher.LoginState.Ok)
                {
                    if (!await ApplyModernSignedInStateAsync(loginResult, authenticatedAccount, username, updateChecked: true, loginCts.Token).ConfigureAwait(false))
                        return;

                    // 仅当账号保存了可静默续期的凭据时启用下次自动登录；用户主动取消勾选时记录为关闭
                    _settings.ModernAutoSignIn = CanModernSilentAutoSignIn(authenticatedAccount);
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
                if (action == AfterLoginAction.Repair && IsGameOpen())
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
                string pinnedAccountId = null;
                string pinnedSndaId = null;
                await RunOnUiThreadAsync(() =>
                {
                    if (IsLoggingIn || IsLaunchingGame || !IsModernLoggedIn)
                        return;

                    pinnedAccountId = _modernAccountId;
                    pinnedSndaId = _modernAccountSndaId;
                    LoginMessage = string.Empty;
                    IsLaunchingGame = true;
                    IsEnabled = false;
                    started = true;
                });

                if (!started)
                    return;

                try
                {
                    var updateCheckedForTarget = IsModernUpdateCheckedForCurrentTarget();
                    if (action is AfterLoginAction.Repair or AfterLoginAction.UpdateOnly || !updateCheckedForTarget)
                    {
                        if (!await CheckPreLaunchGatesAsync().ConfigureAwait(false))
                            return;

                        if (Area == null || Area.Areaid == "-1")
                        {
                            await LoadServersAsync().ConfigureAwait(false);
                        }

                        if (Area == null || Area.Areaid == "-1")
                        {
                            _dialogService.Show("未能获取到服务器列表,无法检查更新", "XIVLauncherCN", DialogButtons.OK, DialogIcon.Error);
                            return;
                        }
                    }

                    if (action == AfterLoginAction.Repair)
                    {
                        if (!await TryRepairGameAsync().ConfigureAwait(false))
                            return;

                        // Only "Launch game" continues through the normal session and runtime checks.
                        action = AfterLoginAction.Start;
                    }

                    var pinnedAccount = ResolvePinnedModernAccount(pinnedAccountId, pinnedSndaId);
                    Launcher.LoginResult resultToProcess;
                    if (action == AfterLoginAction.UpdateOnly)
                    {
                        resultToProcess = await Launcher.CheckGameUpdate(Area, _settings.GamePath, forceBaseVersion: false).ConfigureAwait(false);
                    }
                    else
                    {
                        // 绑定账号已被删除或与当前会话不一致时立即失效，避免静默切换至其他已存账号启动
                        if (!IsModernLoggedIn
                            || !string.Equals(_modernAccountId, pinnedAccountId, StringComparison.Ordinal)
                            || ((!string.IsNullOrEmpty(pinnedAccountId) || !string.IsNullOrEmpty(pinnedSndaId)) && pinnedAccount == null))
                        {
                            _dialogService.Show("当前登录账号已失效或已被移除，请重新登录。", "XIVLauncherCN", DialogButtons.OK, DialogIcon.Information);
                            await RunOnUiThreadAsync(() => ResetModernSession()).ConfigureAwait(false);
                            return;
                        }

                        if (!updateCheckedForTarget)
                        {
                            var checkResult = await Launcher.CheckGameUpdate(Area, _settings.GamePath, false).ConfigureAwait(false);
                            if (checkResult.State != Launcher.LoginState.Ok)
                            {
                                checkResult.Area = Area;
                                checkResult.Areas = SdoAreas.ToArray();
                                var handleAction = checkResult.State == Launcher.LoginState.NeedsPatchGame
                                    ? AfterLoginAction.UpdateOnly
                                    : action;
                                await TryProcessLoginResult(checkResult, false, handleAction).ConfigureAwait(false);
                                if (checkResult.State == Launcher.LoginState.NeedsPatchGame)
                                {
                                    // 检测到游戏补丁时先完成更新，保留在大厅并清空旧会话以便下次点击直接刷新启动
                                    _modernLoginResult = null;
                                    _modernLoginObtainedAtUtc = default;
                                }
                                ClearModernUpdateCheckedState();
                                return;
                            }

                            MarkModernUpdateCheckedForCurrentTarget();
                        }

                        if (!await PrepareGameRuntimeAsync().ConfigureAwait(false))
                            return;

                        // 更新检查和运行环境下载可能耗时较长，重新核验绑定账号。
                        pinnedAccount = ResolvePinnedModernAccount(pinnedAccountId, pinnedSndaId);
                        if (!IsModernLoggedIn
                            || !string.Equals(_modernAccountId, pinnedAccountId, StringComparison.Ordinal)
                            || ((!string.IsNullOrEmpty(pinnedAccountId) || !string.IsNullOrEmpty(pinnedSndaId)) && pinnedAccount == null))
                        {
                            _dialogService.Show("当前登录账号已失效或已被移除，请重新登录。", "XIVLauncherCN", DialogButtons.OK, DialogIcon.Information);
                            await RunOnUiThreadAsync(() => ResetModernSession()).ConfigureAwait(false);
                            return;
                        }

                        var needsRefresh = _modernLoginResult == null
                            || (_modernLoginResult.OauthLogin?.LoginType != LoginType.WeGameSid
                                && (DateTime.UtcNow - _modernLoginObtainedAtUtc) >= ModernSessionRefreshThreshold);

                        if (needsRefresh)
                        {
                            if (pinnedAccount == null)
                            {
                                _dialogService.Show("登录会话已过期，请重新登录。", "XIVLauncherCN", DialogButtons.OK, DialogIcon.Information);
                                await RunOnUiThreadAsync(() => ResetModernSession()).ConfigureAwait(false);
                                return;
                            }

                            using var refreshCts = new CancellationTokenSource();
                            var refreshed = await AuthenticateModernSilentAsync(
                                pinnedAccount,
                                refreshCts,
                                allowCaptcha: false).ConfigureAwait(false);

                            var sndaMismatch = refreshed != null
                                && !string.IsNullOrEmpty(pinnedSndaId)
                                && !string.IsNullOrEmpty(refreshed.OauthLogin?.SndaId)
                                && !string.Equals(refreshed.OauthLogin.SndaId, pinnedSndaId, StringComparison.Ordinal);

                            if (refreshed == null || refreshed.State != Launcher.LoginState.Ok || sndaMismatch)
                            {
                                _dialogService.Show("登录会话已过期，请重新登录。", "XIVLauncherCN", DialogButtons.OK, DialogIcon.Information);
                                await RunOnUiThreadAsync(() => ResetModernSession()).ConfigureAwait(false);
                                return;
                            }

                            _modernLoginResult = refreshed;
                            _modernLoginObtainedAtUtc = DateTime.UtcNow;
                        }

                        var cachedResult = _modernLoginResult;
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

                        // 游戏正常退出且启动器保持开启时：若绑定账号可自动续期则停留在最终大厅并清空已消费的一次性会话，
                        // 下次点击“开始游戏”会自动刷新会话；否则退回登录页。
                        var postExitAccount = ResolvePinnedModernAccount(pinnedAccountId, pinnedSndaId);
                        if (CanModernSilentAutoSignIn(postExitAccount))
                        {
                            _modernLoginResult = null;
                            _modernLoginObtainedAtUtc = default;
                            ClearModernUpdateCheckedState();
                        }
                        else
                        {
                            await RunOnUiThreadAsync(() => ResetModernSession()).ConfigureAwait(false);
                        }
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
            var (loginResult, effectiveAction, _) = await AuthenticateAndSaveAccountAsync(
                loginType,
                username,
                inputPassword,
                doingAutoLogin,
                action,
                loginCts).ConfigureAwait(false);

            if (loginCts.IsCancellationRequested || loginResult == null)
                return;

            bool shouldExitLauncher = await TryProcessLoginResult(loginResult, false, effectiveAction).ConfigureAwait(false);

            if (shouldExitLauncher && (_settings.ExitLauncherAfterGameExit ?? true))
                _appLifetime.Exit(0);
        }

        private async Task<(Launcher.LoginResult Result, AfterLoginAction EffectiveAction, XivAccount AuthenticatedAccount)> AuthenticateAndSaveAccountAsync(
            LoginType loginType,
            string username,
            string inputPassword,
            bool doingAutoLogin,
            AfterLoginAction action,
            CancellationTokenSource loginCts)
        {
            if (!await CheckPreLaunchGatesAsync().ConfigureAwait(false))
                return (null, action, null);

            if (Area == null || Area.Areaid == "-1")
            {
                _dialogService.Show(
                    "未能获取到服务器列表,无法登陆",
                    "XIVLauncherCN", DialogButtons.OK, DialogIcon.Error);
                return (null, action, null);
            }

            if (action == AfterLoginAction.Repair)
            {
                if (!await TryRepairGameAsync(loginCts.Token).ConfigureAwait(false))
                    return (null, action, null);

                action = AfterLoginAction.Start;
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
                                return (null, action, null);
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

                        var weGame = AppServices.Platform.WeGameLogin;
                        if (weGame == null)
                        {
                            _dialogService.Show("当前平台不支持 WeGame 抓包，请在 Windows 上登录。", "WeGame 登录", DialogButtons.OK, DialogIcon.Information);
                            return (null, action, null);
                        }

                        var captured = await weGame.LoginAsync(_settings, _filePickerService, _dialogService,
                            new Progress<string>(msg => LoginMessage = msg), loginCts.Token).ConfigureAwait(false);
                        if (captured == null)
                            return (null, action, null);

                        (username, serect) = captured.Value;
                        finalLoginType = LoginType.WeGameToken;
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
                    return (null, action, null);
                }
                else
                {
                    throw;
                }
            }

            var loginResult = await TryLoginToGame(finalLoginType, loginType, username, serect, doingAutoLogin, action, loginCts).ConfigureAwait(false);

            if (loginCts.IsCancellationRequested || loginResult == null)
                return (null, action, null);

            loginResult.Area = Area;
            loginResult.Areas = SdoAreas.ToArray();
            if (loginResult.State == Launcher.LoginState.NeedsPatchGame)
            {
                // 如果需要打补丁且登陆异常，登陆异常状态会覆盖掉NeedsPatchGame，除非和国际服一样，登陆成功才能获取到补丁信息
                // 所以直接改成打完补丁再登陆一遍算了
                // 其实把补丁写到PendingPatches里面也行，通过PendingPatches是否为空来判定是否打补丁
                // 但是考虑到tgt的有效期也就十分钟(大概)
                // 网烂硬盘卡的人打完补丁，tgt也失效了，还得重新登陆
                // 所以还是打好补丁再登陆吧
                action = AfterLoginAction.UpdateOnly;
            }

            XivAccount authenticatedAccount = null;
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
                    authenticatedAccount = AccountManager.Accounts.FirstOrDefault(a => a.Id == accountToSave.Id) ?? accountToSave;
                }
            }

            Log.Information("[LR] {State} {NumPatches} {Playable}",
                        loginResult.State,
                        loginResult.PendingPatches?.Length,
                        loginResult.OauthLogin?.Playable);
            if (AccountManager.CredProvider != null)
                await AccountManager.CredProvider.ClearCache().ConfigureAwait(false);
            serect = null;

            return (loginResult, action, authenticatedAccount);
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

                var checkResult = await Launcher.CheckGameUpdate(Area, gamePath, forceBaseVersion: false).ConfigureAwait(false);
                if (checkResult.State != Launcher.LoginState.Ok || action == AfterLoginAction.UpdateOnly)
                    return checkResult;

                // Modern sign-in opens the lobby, where repair is available without Proton or Wine.
                if (action != AfterLoginAction.SignInOnly && !await PrepareGameRuntimeAsync(loginCts).ConfigureAwait(false))
                    return null;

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
                            _ = RunOnUiThreadAsync(() => LoginMessage = $"确认码: {code}");
                        },
                        null
                        ).ConfigureAwait(false);

                    case LoginType.SdoQrCode:
                        return await Launcher.SdoAuth.LoginByScanQrCode(autoLogin, loginCts, (qrBytes) =>
                        {
                            _ = RunOnUiThreadAsync(() => QrCodeBytes = qrBytes);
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
                        var account = AccountManager.Accounts.FirstOrDefault(x => x.UserName == username);
                        if (account != null)
                        {
                            if (sdoLoginEx.RemoveAutoLoginSessionKey)
                                account.AutoLoginSessionKey = null;
                            if (sdoLoginEx.RemoveKeepLoginKey)
                                account.KeepLoginKey = null;
                            AccountManager.Save(account);
                        }
                    }

                    // WeGameToken: 仅在服务端明确拒绝 token 时清理 Password，排除通行证主备域名全挂等临时故障。
                    // 比对解密后的值, 避免自动抓包刚刚取到的 capUserId 命中别的账号时误清。
                    if (sdoLoginEx.RemoveWeGameToken && fallbackLoginType == LoginType.WeGameToken && !string.IsNullOrEmpty(username))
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
                        "Version information could not be read from your game files.\n\nChoose \"Repair game files\" in XIVLauncher or reinstall the game."), ex.Message);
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
