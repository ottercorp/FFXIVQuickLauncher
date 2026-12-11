using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CheapLoc;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;
using XIVLauncher.Common;
using XIVLauncher.Common.Dalamud;
using XIVLauncher.Common.PlatformAbstractions;
using XIVLauncher.Common.Util;
using XIVLauncher.Services;
using XIVLauncher.Support;

namespace XIVLauncher.Windows.ViewModel
{
    public partial class MainWindowViewModel
    {
        public class ProcessInfo
        {
            public string ProcessName { get; set; }
            public int ProcessId { get; set; }
        }

        public class FfxivProcess : ObservableObject
        {
            private string _displayName;
            public string DisplayName
            {
                get => _displayName;
                set => SetProperty(ref _displayName, value);
            }

            private bool _hasInjected;
            public bool HasInjected
            {
                get => _hasInjected;
                set => SetProperty(ref _hasInjected, value);
            }

            public int ProcessId;

            public FfxivProcess(Process p)
            {
                ProcessId = p.Id;
                try
                {
                    _displayName = $"{p.Id} ({p.StartTime})";
                }
                catch (Exception)
                {
                    // 非管理员权限下访问高权限游戏进程时可能无法读取启动时间，降级仅显示 PID
                    _displayName = $"PID {p.Id} (需管理员权限)";
                }

                try
                {
                    _hasInjected = DetectDalamud(p);
                }
                catch (Exception)
                {
                    _hasInjected = false;
                }
            }

            public static bool DetectDalamud(Process p)
            {
                return p.Modules.Cast<ProcessModule>().Any(m => m.ModuleName.Contains("Dalamud.dll"));
            }
        }

        public void SwitchMode()
        {
            SwitchCard((LoginCardTransitionerIndex == (int)LoginCard.InjectMode) ? LoginCard.MainPage : LoginCard.InjectMode);
        }

        private void StartProcessPolling()
        {
            // 仅在传统模式且非调试状态下自动提权重启；现代模式或调试模式下保持当前窗口直接轮询，
            // 避免终止调试会话或关闭已登录窗口并打开未登录新窗口。
            if (!PlatformHelpers.IsElevated())
            {
                if (!IsModernUi && !Debugger.IsAttached)
                {
                    Log.Error("当前XLCN并非管理器权限");
                    _appLifetime.RestartElevated("--inject");
                    return;
                }

                Log.Warning("当前未以管理员权限运行（现代模式或调试模式），将在当前窗口中直接扫描游戏进程");
            }

            CancellationToken token;
            lock (_injectPollLock)
            {
                if (_injectPollCts != null)
                {
                    try
                    {
                        _injectPollCts.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                    }

                    _injectPollCts.Dispose();
                }

                _injectPollCts = new CancellationTokenSource();
                token = _injectPollCts.Token;
            }

            _ = RefreshFfxivProcessAsync(token);
        }

        private void StopProcessPolling()
        {
            lock (_injectPollLock)
            {
                if (_injectPollCts != null)
                {
                    try
                    {
                        _injectPollCts.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                    }

                    _injectPollCts.Dispose();
                    _injectPollCts = null;
                }
            }
        }

        public async Task RefreshFfxivProcessAsync(CancellationToken cancellationToken)
        {
            try
            {
                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));

                while (!cancellationToken.IsCancellationRequested)
                {
                    await RefreshFfxivProcessOnceAsync(cancellationToken).ConfigureAwait(false);

                    if (!await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                        break;
                }
            }
            catch (OperationCanceledException)
            {
                // Normal cancellation when leaving inject mode or closing the window
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error while polling FFXIV processes");
            }
        }

        private async Task RefreshFfxivProcessOnceAsync(CancellationToken cancellationToken)
        {
            var snapshots = await Task.Run(() =>
            {
                var processes = AppUtil.GetGameProcess().ToList();
                var list = new List<FfxivProcess>(processes.Count);
                foreach (var process in processes)
                {
                    try
                    {
                        list.Add(new FfxivProcess(process));
                    }
                    catch (Exception ex)
                    {
                        Log.Verbose(ex, "Skipping exited or inaccessible FFXIV process");
                    }
                    finally
                    {
                        process.Dispose();
                    }
                }

                return list;
            }, cancellationToken).ConfigureAwait(false);

            if (cancellationToken.IsCancellationRequested)
                return;

            await RunOnUiThreadAsync(() =>
            {
                var currentSelectedProcessId = SelectedProcess?.ProcessId;

                for (int i = FfxivProcessCollection.Count - 1; i >= 0; i--)
                {
                    if (!snapshots.Any(p => p.ProcessId == FfxivProcessCollection[i].ProcessId))
                    {
                        FfxivProcessCollection.RemoveAt(i);
                        Log.Verbose("Refreshing Processes...(Remove)");
                    }
                }

                foreach (var snapshot in snapshots)
                {
                    var existing = FfxivProcessCollection.FirstOrDefault(p => p.ProcessId == snapshot.ProcessId);
                    if (existing == null)
                    {
                        FfxivProcessCollection.Add(snapshot);
                        Log.Verbose("Refreshing Processes...(Add)");
                    }
                    else if (existing.HasInjected != snapshot.HasInjected)
                    {
                        existing.HasInjected = snapshot.HasInjected;
                    }
                }

                if (currentSelectedProcessId.HasValue)
                {
                    SelectedProcess = FfxivProcessCollection.FirstOrDefault(p => p.ProcessId == currentSelectedProcessId.Value);
                }
            }).ConfigureAwait(false);

            Log.Verbose("Refreshing Processes...");
        }

        public async Task TryInjectGameAsync()
        {
            FfxivProcess selectedProcess = null;
            var shouldProceed = false;

            await RunOnUiThreadAsync(() =>
            {
                if (IsInjecting || SelectedProcess == null)
                    return;

                selectedProcess = SelectedProcess;
                IsInjecting = true;
                IsLoadingDialogOpen = true;
                LoadingDialogMessage = "注入灵魂中...";
                shouldProceed = true;
            });

            if (!shouldProceed)
                return;

            try
            {
                if (!PlatformHelpers.IsElevated())
                {
                    if (!IsModernUi && !Debugger.IsAttached)
                    {
                        Log.Error("当前XLCN并非管理器权限");
                        _appLifetime.RestartElevated("--inject");
                        return;
                    }

                    if (!CanAccessProcessForInjection(selectedProcess.ProcessId))
                    {
                        if (Debugger.IsAttached)
                        {
                            await DialogBuilder
                                .NewFrom("目标游戏进程以管理员权限运行，当前调试进程权限不足，无法直接注入。\n请以管理员身份运行调试环境后重试。")
                                .WithIcon(DialogIcon.Warning)
                                .WithButtons(DialogButtons.OK)
                                .WithCaption("注入器模式")
                                .ShowAsync(_dialogService);
                            return;
                        }

                        var confirmElevate = await DialogBuilder
                            .NewFrom("目标游戏进程以管理员权限运行，注入需要管理员权限。\n是否以管理员身份重启启动器？（当前登录状态将会重置）")
                            .WithIcon(DialogIcon.Warning)
                            .WithButtons(DialogButtons.YesNo)
                            .WithCaption("注入器模式")
                            .ShowAsync(_dialogService);

                        if (confirmElevate == DialogResult.Yes)
                        {
                            _appLifetime.RestartElevated("--inject");
                        }

                        return;
                    }
                }

                if (selectedProcess.HasInjected)
                {
                    await DialogBuilder
                        .NewFrom("当前选择的进程已经注入了")
                        .WithButtons(DialogButtons.OK)
                        .WithCaption("XIVLauncherCN")
                        .ShowAsync(_dialogService);
                }
                else if (await InjectGame(selectedProcess.ProcessId))
                {
                    await RunOnUiThreadAsync(() => selectedProcess.HasInjected = true);

                    var dialog = await DialogBuilder
                        .NewFrom("注入完成,是否退出XIVLauncherCN?")
                        .WithButtons(DialogButtons.YesNo)
                        .WithCaption("XIVLauncherCN")
                        .ShowAsync(_dialogService);
                    if (dialog == DialogResult.Yes)
                    {
                        _appLifetime.Exit(0);
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                await DialogBuilder.NewFromUnexpectedException(ex, "InjectGame")
                    .ShowAsync(_dialogService);
            }
            finally
            {
                await RunOnUiThreadAsync(() =>
                {
                    IsLoadingDialogOpen = false;
                    IsInjecting = false;
                });

                ActivateRequested?.Invoke();
            }
        }

        private static bool CanAccessProcessForInjection(int gamePid)
        {
            try
            {
                using var gameProc = Process.GetProcessById(gamePid);
                return !string.IsNullOrEmpty(gameProc.MainModule?.FileName);
            }
            catch (Exception)
            {
                return false;
            }
        }

        public async Task<bool> InjectGame(int gamePid, bool noThird = false, bool noPlugins = false)
        {
            string gameExePath;
            using (var gameProc = Process.GetProcessById(gamePid))
            {
                gameExePath = gameProc.MainModule?.FileName;
            }

            var gameExeFolder = Path.GetDirectoryName(gameExePath);
            var gamePath = new DirectoryInfo(gameExeFolder!).Parent;
            Log.Information("GameExePath:{GameExePath},GameExeFolder:{GameExeFolder},GamePath:{GamePath}", gameExePath, gameExeFolder, gamePath);

            if (!DalamudLauncher.CanRunDalamud(gamePath, new DirectoryInfo(Paths.RoamingPath), _settings.DalamudRolloutBucket))
            {
                await _dialogService.ShowAsync($"""
                    {Loc.Localize("DalamudIncompatible", "Dalamud was not yet updated for your current game version.\nThis is common after patches, so please be patient or ask on the Discord for a status update!")}
                    GameExePath:{gameExePath}
                    GameExeFolder:{gameExeFolder}
                    GamePath:{gamePath}
                    GameVersion:{Repository.Ffxiv.GetVer(gamePath)}
                    """,
                    "XIVLauncherCN", DialogButtons.OK, DialogIcon.Information);
                return false;
            }

            var dalamudLauncher = new DalamudLauncher(AppServices.Platform.CreateDalamudRunner(), LauncherAppState.DalamudUpdater, DalamudLoadMethod.DllInject,
                gamePath,
                new DirectoryInfo(Paths.RoamingPath),
                new DirectoryInfo(Paths.RoamingPath),
                _settings.Language.GetValueOrDefault(ClientLanguage.ChineseSimplified),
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

                await _dialogService.ShowAsync(
                    Loc.Localize("DalamudVc2019RedistError",
                        "The XIVLauncher in-game addon needs the Microsoft Visual C++ 2015-2019 redistributable to be installed to continue. Please install it from the Microsoft homepage."),
                    "XIVLauncherCN", DialogButtons.OK, DialogIcon.Warning).ConfigureAwait(false);
            }
            catch (IDalamudCompatibilityCheck.ArchitectureNotSupportedException ex)
            {
                Log.Error(ex, "Architecture not supported");

                await _dialogService.ShowAsync(
                    Loc.Localize("DalamudArchError",
                        "Dalamud cannot run your computer's architecture. Please make sure that you are running a 64-bit version of Windows.\nIf you are using Windows on ARM, please make sure that x64-Emulation is enabled for XIVLauncher."),
                    "XIVLauncherCN", DialogButtons.OK, DialogIcon.Warning).ConfigureAwait(false);
            }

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

                await DialogBuilder
                    .NewFrom(ensurementErrorMessage)
                    .WithIcon(DialogIcon.Warning)
                    .WithButtons(DialogButtons.OK)
                    .WithShowHelpLinks()
                    .ShowAsync(_dialogService).ConfigureAwait(false);
            }

            await Troubleshooting.LogTroubleshootingAsync().ConfigureAwait(false);
            if (!dalamudOk)
            {
                await _dialogService.ShowAsync("Dalamud尚未下载完成", "注入失败", DialogButtons.OK, DialogIcon.Error).ConfigureAwait(false);
                return false;
            }

            await Task.Run(() => dalamudLauncher.Inject(gamePid, noPlugins)).ConfigureAwait(false);
            return true;
        }
    }
}
