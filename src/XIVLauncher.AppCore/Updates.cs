using System;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using CheapLoc;
using Serilog;
using Velopack;
using Velopack.Locators;
using XIVLauncher.Common;
using XIVLauncher.Common.Util;
using XIVLauncher.Serialization;
using XIVLauncher.Services;

#nullable enable

namespace XIVLauncher
{
    public class Updates
    {
        public event Action<bool>? OnUpdateCheckFinished;
        private const string UPDATE_URL = ServerAddress.S3Address + "/xivlauncher-cn";

#if DEV_SERVER
        private const string LEASE_META_URL = "http://localhost:5025/Launcher/GetLease";
        private const string LEASE_FILE_URL = "http://localhost:5025/Launcher/GetFile";
#else
        private const string LEASE_META_URL = ServerAddress.MainAddress + "/Launcher/GetLease";
        private const string LEASE_FILE_URL = ServerAddress.MainAddress + "/Launcher/GetFile";
#endif

        private const string TRACK_RELEASE = "Release";
        private const string TRACK_PRERELEASE = "Prerelease";

        public static Lease? UpdateLease { get; private set; }

#pragma warning disable CS8618
        [SuppressMessage("ReSharper", "UnusedAutoPropertyAccessor.Local")]
        public class ErrorNewsData
        {
            [JsonPropertyName("until")]
            public uint ShowUntil { get; set; }

            [JsonPropertyName("message")]
            public string Message { get; set; }

            [JsonPropertyName("isError")]
            public bool IsError { get; set; }
        }
#pragma warning restore CS8618

        [Flags]
        public enum LeaseFeatureFlags
        {
            None = 0,
            GlobalDisableDalamud = 1,
            ForceProxyDalamudAndAssets = 1 << 1,
        }

#pragma warning disable CS8618
        public class Lease
        {
            public bool Success { get; set; }

            public string? Message { get; set; }

            public string? CutOffBootver { get; set; }

            public string FrontierUrl { get; set; }

            public LeaseFeatureFlags Flags { get; set; }

            public string ReleasesList { get; set; }

            public DateTime? ValidUntil { get; set; }
        }
#pragma warning restore CS8618

        private const string FAKE_URL_PREFIX = "https://example.com/";

        // private class FakeSquirrelFileDownloader : IFileDownloader
        // {
        //     private readonly Lease lease;
        //     private readonly HttpClient client = new();
        //
        //     public FakeSquirrelFileDownloader(Lease lease, bool prerelease)
        //     {
        //         this.lease = lease;
        //         client.DefaultRequestHeaders.AddWithoutValidation("X-XL-Track", prerelease ? TRACK_PRERELEASE : TRACK_RELEASE);
        //     }
        //
        //     public async Task DownloadFile(string url, string targetFile, Action<int> progress)
        //     {
        //         Log.Verbose("FakeSquirrel: DownloadFile from {Url} to {Target}", url, targetFile);
        //         var fileNeeded = url.Substring(FAKE_URL_PREFIX.Length);
        //
        //         using var response = await client.GetAsync($"{LEASE_FILE_URL}/{fileNeeded}", HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        //         response.EnsureSuccessStatusCode();
        //         using var contentStream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        //
        //         using Stream fileStream = File.Open(targetFile, FileMode.Create);
        //         await contentStream.CopyToAsync(fileStream).ConfigureAwait(false);
        //         fileStream.Close();
        //
        //         Log.Verbose("FakeSquirrel: OK, downloaded {NumBytes}b for {File}", response.Content.Headers.ContentLength, fileNeeded);
        //     }
        //
        //     public Task<byte[]> DownloadUrl(string url)
        //     {
        //         Log.Verbose("FakeSquirrel: DownloadUrl from {Url}", url);
        //         var fileNeeded = url.Substring(FAKE_URL_PREFIX.Length);
        //
        //         if (fileNeeded.StartsWith("RELEASES", StringComparison.Ordinal))
        //             return Task.FromResult(Encoding.UTF8.GetBytes(lease.ReleasesList));
        //
        //         throw new ArgumentException($"DownloadUrl called for unknown file: {url}");
        //     }
        // }

        public class LeaseAcquisitionException : Exception
        {
            public LeaseAcquisitionException(string message)
                : base($"Couldn't acquire lease: {message}")
            {
            }
        }

        private class UpdateResult
        {
            public UpdateResult(UpdateManager manager, Lease lease)
            {
                Manager = manager;
                Lease = lease;
            }

            public UpdateManager Manager { get; private set; }
            public Lease Lease { get; private set; }
        }

        // private static async Task<UpdateResult> LeaseUpdateManager(bool prerelease)
        // {
        //     using var client = new HttpClient
        //     {
        //         DefaultRequestHeaders =
        //         {
        //             UserAgent = { new ProductInfoHeaderValue("XIVLauncherCN", AppUtil.GetGitHash()) }
        //         }
        //     };
        //     client.DefaultRequestHeaders.AddWithoutValidation("X-XL-Track", prerelease ? TRACK_PRERELEASE : TRACK_RELEASE);
        //     client.DefaultRequestHeaders.AddWithoutValidation("X-XL-LV", "0");
        //     client.DefaultRequestHeaders.AddWithoutValidation("X-XL-HaveVersion", AppUtil.GetAssemblyVersion());
        //     client.DefaultRequestHeaders.AddWithoutValidation("X-XL-HaveAddon", App.Settings.InGameAddonEnabled ? "yes" : "no");
        //     client.DefaultRequestHeaders.AddWithoutValidation("X-XL-FirstStart", App.Settings.VersionUpgradeLevel == 0 ? "yes" : "no");
        //     client.DefaultRequestHeaders.AddWithoutValidation("X-XL-HaveWine", EnvironmentSettings.IsWine ? "yes" : "no");
        //
        //     var response = await client.GetAsync(LEASE_META_URL).ConfigureAwait(false);
        //     response.EnsureSuccessStatusCode();
        //
        //     if (response.Headers.TryGetValues("X-XL-Canary", out var values) &&
        //         values.FirstOrDefault() == "yes")
        //     {
        //         Log.Information("Updates: Received canary track lease!");
        //     }
        //
        //     var leaseData = JsonConvert.DeserializeObject<Lease>(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
        //
        //     if (!leaseData.Success)
        //         throw new LeaseAcquisitionException(leaseData.Message!);
        //
        //     var fakeDownloader = new FakeSquirrelFileDownloader(leaseData, prerelease);
        //     var manager = new UpdateManager(FAKE_URL_PREFIX, "XIVLauncherCN", null, fakeDownloader);
        //
        //     return new UpdateResult(manager, leaseData);
        // }

        public static async Task<ErrorNewsData?> GetErrorNews()
        {
            ErrorNewsData? newsData = null;

            try
            {
                const string NEWS_URL = "https://gist.githubusercontent.com/goaaats/5968072474f79b066a60854d38b95280/raw/xl-news.txt";

                using var client = new HttpClient
                {
                    Timeout = TimeSpan.FromSeconds(10),
                };
                client.DefaultRequestHeaders.Add("User-Agent", PlatformHelpers.GetVersion());

                var text = await client.GetStringAsync(NEWS_URL).ConfigureAwait(false);
                newsData = JsonSerializer.Deserialize(text, AppCoreJsonContext.Default.ErrorNewsData);
            }
            catch (Exception newsEx)
            {
                Log.Error(newsEx, "Could not get error news");
            }

            return DateTimeOffset.UtcNow.ToUnixTimeSeconds() > newsData?.ShowUntil ? null : newsData;
        }

        public static bool HaveFeatureFlag(LeaseFeatureFlags flag)
        {
            return UpdateLease != null && UpdateLease.Flags.HasFlag(flag);
        }

        internal static string NormalizeChannel(string? channel) => channel?.Trim().ToLowerInvariant() ?? string.Empty;

        internal static bool IsValidChannel(string channel)
        {
            return !string.IsNullOrWhiteSpace(channel)
                && System.Text.RegularExpressions.Regex.IsMatch(channel, @"\A[A-Za-z0-9._-]+\z");
        }

#if XL_NOAUTOUPDATE
        public static bool Enabled => false;
#else
        public static bool Enabled => !EnvironmentSettings.IsDisableUpdates &&
            !(OperatingSystem.IsMacOS() && Environment.ProcessPath?.StartsWith("/Volumes/", StringComparison.Ordinal) == true);
#endif

        internal static string? PreviewChannel => !VelopackLocator.IsCurrentSet ? null : VelopackLocator.Current.Channel switch
        {
            "linux-x64-beta" or "osx-arm64-beta" => "beta",
            "win-preview" => "win-preview",
            _ => null
        };

        // Settings use the historical "win" and "beta" names on all platforms.
        private static string GetChannel(string channel)
        {
            if (OperatingSystem.IsWindows())
                return channel;

            var platform = OperatingSystem.IsMacOS() ? "osx-arm64" : "linux-x64";
            return channel == "beta" ? platform + "-beta" : platform;
        }

        private static UpdateManager CreateManager(string channel)
        {
            var feed = GetChannel(channel);
            var url = OperatingSystem.IsWindows() ? UPDATE_URL : UPDATE_URL + "/unix";
            return new UpdateManager(url, new UpdateOptions
            {
                ExplicitChannel = feed,
                AllowVersionDowngrade = OperatingSystem.IsWindows() || feed != VelopackLocator.Current.Channel
            });
        }

        public async Task Run(
            bool downloadPrerelease,
            IChangelogPresenter? changelogPresenter = null,
            IDialogService? dialogService = null,
            IAppLifetime? appLifetime = null,
            string[]? restartArgs = null,
            Action<int>? progress = null,
            CancellationToken cancelToken = default)
        {
#if RELEASENOUPDATE
            OnUpdateCheckFinished?.Invoke(true);
            return;
#endif
            // GitHub requires TLS 1.2, we need to hardcode this for Windows 7
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;

            var presenter = changelogPresenter ?? AppServices.Changelog;
            var dialog = dialogService ?? AppServices.Dialog;
            var lifetime = appLifetime ?? AppServices.Lifetime;

            try
            {
                var channel = NormalizeChannel(LauncherAppState.Settings?.UpdateChannel);
                if (!IsValidChannel(channel))
                    channel = "win";

                if (downloadPrerelease && !OperatingSystem.IsWindows())
                    channel = "beta";

                var mgr = CreateManager(channel);
                UpdateInfo? newRelease;
                try
                {
                    var check = mgr.CheckForUpdatesAsync();
                    if (OperatingSystem.IsWindows())
                        newRelease = await check;
                    else
                    {
                        // WaitAsync can stop waiting before the underlying request fails.
                        _ = check.ContinueWith(static t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                        newRelease = await check.WaitAsync(TimeSpan.FromSeconds(6), cancelToken);
                    }
                }
                catch (HttpRequestException ex) when (OperatingSystem.IsWindows() && ex.StatusCode == HttpStatusCode.NotFound && channel == "win-preview")
                {
                    // The preview feed does not exist until the first manual release.
                    newRelease = null;
                }
                catch (HttpRequestException ex) when (OperatingSystem.IsWindows() && ex.StatusCode == System.Net.HttpStatusCode.NotFound
                                                      && channel != "win" && channel != "beta")
                {
                    Log.Warning("Update channel {Channel} not found, checking win instead", channel);
                    mgr = CreateManager("win");
                    newRelease = await mgr.CheckForUpdatesAsync();
                }

                if (newRelease != null)
                {
                    var changelog = newRelease.TargetFullRelease.NotesMarkdown;
                    // download new version
                    await mgr.DownloadUpdatesAsync(newRelease, progress, cancelToken);
                    cancelToken.ThrowIfCancellationRequested();
                    if (!OperatingSystem.IsWindows())
                    {
                        mgr.ApplyUpdatesAndRestart(newRelease, restartArgs);
                        return;
                    }

                    try
                    {
                        presenter.ShowUpdateNotice(
                            newRelease.TargetFullRelease.Version.ToString(),
                            changelog,
                            () => mgr.ApplyUpdatesAndRestart(newRelease, restartArgs));

                        OnUpdateCheckFinished?.Invoke(false);
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "Could not show changelog window");
                        mgr.ApplyUpdatesAndRestart(newRelease, restartArgs);
                    }
                }
                else
                {
                    this.OnUpdateCheckFinished?.Invoke(true);
                }

                #region OldSquirrel

                //                 var updateResult = await LeaseUpdateManager(downloadPrerelease).ConfigureAwait(false);
                //                 UpdateLease = updateResult.Lease;
                //
                //                 // Log feature flags
                //                 try
                //                 {
                //                     var flags = string.Join(", ", Enum.GetValues(typeof(LeaseFeatureFlags))
                //                                                       .Cast<LeaseFeatureFlags>()
                //                                                       .Where(f => UpdateLease.Flags.HasFlag(f))
                //                                                       .Select(f => f.ToString()));
                //
                //                     Log.Information("Feature flags: {Flags}", flags);
                //                 }
                //                 catch (Exception ex)
                //                 {
                //                     Log.Error(ex, "Could not log feature flags");
                //                 }
                //
                //                 using var updateManager = updateResult.Manager;
                //
                //                 // TODO: is this allowed?
                //                 SquirrelAwareApp.HandleEvents(
                //                     onInitialInstall: v => updateManager.CreateShortcutForThisExe(),
                //                     onAppUpdate: v => updateManager.CreateShortcutForThisExe(),
                //                     onAppUninstall: v =>
                //                     {
                //                         updateManager.RemoveShortcutForThisExe();
                //
                //                         if (CustomMessageBox.Show(Loc.Localize("UninstallQuestion", "Sorry to see you go!\nDo you want to delete all of your saved settings, plugins and passwords?"), "XIVLauncher",
                //                                 MessageBoxButton.YesNo, MessageBoxImage.Question, false, false)
                //                             == MessageBoxResult.Yes)
                //                         {
                //                             try
                //                             {
                //                                 var mgr = new AccountManager(App.Settings);
                //
                //                                 foreach (var account in mgr.Accounts.ToArray())
                //                                 {
                //                                     account.Password = null;
                //                                     mgr.RemoveAccount(account);
                //                                 }
                //                             }
                //                             catch (Exception ex)
                //                             {
                //                                 Log.Error(ex, "Uninstall: Could not delete passwords");
                //                             }
                //
                //                             try
                //                             {
                //                                 // Let's just give this a shot, probably not going to work 100% but
                //                                 // there's not super much we can do about it right now
                //                                 Directory.Delete(Paths.RoamingPath, true);
                //                             }
                //                             catch (Exception ex)
                //                             {
                //                                 Log.Error(ex, "Uninstall: Could not delete roaming directory");
                //                             }
                //                         }
                //                     });
                //
                //                 await updateManager.CheckForUpdate().ConfigureAwait(false);
                //                 ReleaseEntry? newRelease = await updateManager.UpdateApp().ConfigureAwait(false);
                //
                //                 if (newRelease != null)
                //                 {
                //                     try
                //                     {
                //                         // Reset UID cache after updating
                //                         App.UniqueIdCache.Reset();
                //                     }
                //                     catch
                //                     {
                //                         // ignored
                //                     }
                //
                //                     if (changelogWindow == null)
                //                     {
                //                         Log.Error("changelogWindow was null");
                //                         UpdateManager.RestartApp();
                //                         return;
                //                     }
                //
                //                     try
                //                     {
                //                         changelogWindow.Dispatcher.Invoke(() =>
                //                         {
                //                             changelogWindow.UpdateVersion(newRelease.Version.ToString());
                //                             changelogWindow.Show();
                //                             changelogWindow.Closed += (_, _) =>
                //                             {
                //                                 UpdateManager.RestartApp();
                //                             };
                //                         });
                //
                //                         OnUpdateCheckFinished?.Invoke(false);
                //                     }
                //                     catch (Exception ex)
                //                     {
                //                         Log.Error(ex, "Could not show changelog window");
                //                         UpdateManager.RestartApp();
                //                     }
                //                 }
                // #if !XL_NOAUTOUPDATE
                //                 else
                //                     OnUpdateCheckFinished?.Invoke(true);
                // #endif

                #endregion
            }
            catch (Exception ex) when (!OperatingSystem.IsWindows())
            {
                if (ex is OperationCanceledException or TimeoutException)
                    Log.Information("Launcher update skipped or timed out");
                else
                    Log.Warning(ex, "Launcher update failed, continuing with the installed version");
                OnUpdateCheckFinished?.Invoke(true);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Update failed");

                if (ex is HttpRequestException httpRequestException && httpRequestException.StatusCode.HasValue && (int)httpRequestException.StatusCode is 403 or 444 or 522)
                {
                    dialog.Show("错误: " + $"服务器返回了错误代码 {httpRequestException.StatusCode}.\n你的IP可能被WAF封禁, 请前往频道进行上报." + Environment.NewLine + Loc.Localize("updatefailureerror", "XIVLauncher failed to check for updates. This may be caused by internet connectivity issues. Wait a few minutes and try again.\nDisable your VPN, if you have one. You may also have to exclude XIVLauncher from your antivirus.\nIf this continues to fail after several minutes, please check out the FAQ."),
                                "XIVLauncherCN",
                                DialogButtons.OK,
                                DialogIcon.Error,
                                showOfficialLauncher: true);
                }
                else
                {
                    dialog.Show("错误: " + ex.Message + Environment.NewLine + Loc.Localize("updatefailureerror", "XIVLauncher failed to check for updates. This may be caused by internet connectivity issues. Wait a few minutes and try again.\nDisable your VPN, if you have one. You may also have to exclude XIVLauncher from your antivirus.\nIf this continues to fail after several minutes, please check out the FAQ."),
                                "XIVLauncherCN",
                                DialogButtons.OK,
                                DialogIcon.Error,
                                showOfficialLauncher: true);
                }

                lifetime.Exit(1);
            }

            // Reset security protocol after updating
            ServicePointManager.SecurityProtocol = SecurityProtocolType.SystemDefault;
        }
    }
}

#nullable restore
