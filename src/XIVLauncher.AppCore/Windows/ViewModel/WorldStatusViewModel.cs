#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using XIVLauncher.Common;
using XIVLauncher.Common.Game;
using XIVLauncher.Services;
using XIVLauncher.Settings;

namespace XIVLauncher.Windows.ViewModel
{
    /// <summary>
    /// 国际服全局服务（Login/Gate/Auth）徽章展示项。
    /// </summary>
    public sealed class WorldServiceBadgeViewModel
    {
        public WorldServiceBadgeViewModel(WorldServiceStatusItem item)
        {
            Name = item.Name;
            DetailText = item.DetailText ?? string.Empty;
            HasDetail = !string.IsNullOrWhiteSpace(DetailText);
            IsOnline = item.State == WorldRunState.Online;
            IsDegraded = item.State == WorldRunState.Degraded;
            IsOffline = item.State == WorldRunState.Offline;
            StateToolTip = item.State switch
            {
                WorldRunState.Online => "运行中",
                WorldRunState.Degraded => "连接降级",
                WorldRunState.Offline => "维护中",
                _ => "状态未知",
            };
        }

        public string Name { get; }
        public string DetailText { get; }
        public bool HasDetail { get; }
        public bool IsOnline { get; }
        public bool IsDegraded { get; }
        public bool IsOffline { get; }
        public string StateToolTip { get; }
    }

    /// <summary>
    /// 单个服务器行展示项（所有状态均通过图标 + ToolTip 呈现）。
    /// </summary>
    public sealed class WorldStatusRowViewModel
    {
        public WorldStatusRowViewModel(WorldStatusItem item, bool supportsTransferFlags, bool isLastInGroup)
        {
            Name = item.Name;
            IsOnline = item.State == WorldRunState.Online;
            IsDegraded = item.State == WorldRunState.Degraded;
            IsOffline = item.State == WorldRunState.Offline;

            StateToolTip = item.State switch
            {
                WorldRunState.Online => "运行中",
                WorldRunState.Degraded => "连接降级",
                WorldRunState.Offline => "维护中",
                _ => "状态未知",
            };

            IsSpecialPreferred = item.Tier == WorldTier.SpecialPreferred;
            IsPreferred = item.Tier == WorldTier.Preferred;
            IsCongested = item.Tier == WorldTier.Congested;
            TierToolTip = item.Tier switch
            {
                WorldTier.SpecialPreferred => "特别优待服务器",
                WorldTier.Preferred => "优待服务器",
                WorldTier.Congested => "拥挤服务器",
                _ => string.Empty,
            };

            CanCreate = item.CanCreateCharacter == true;
            CannotCreate = item.CanCreateCharacter == false;
            CreationToolTip = CanCreate ? "可创建新角色" : "不可创建新角色";

            ShowTransferFlags = supportsTransferFlags;
            CanTransferIn = item.CanTransferIn == true;
            CanTransferOut = item.CanTransferOut == true;
            TransferInToolTip = CanTransferIn ? "可转入" : "不可转入";
            TransferOutToolTip = CanTransferOut ? "可转出" : "不可转出";

            ShowBottomSeparator = !isLastInGroup;
        }

        public string Name { get; }
        public bool IsOnline { get; }
        public bool IsDegraded { get; }
        public bool IsOffline { get; }
        public string StateToolTip { get; }

        public bool IsSpecialPreferred { get; }
        public bool IsPreferred { get; }
        public bool IsCongested { get; }
        public string TierToolTip { get; }

        public bool CanCreate { get; }
        public bool CannotCreate { get; }
        public string CreationToolTip { get; }

        public bool ShowTransferFlags { get; }
        public bool CanTransferIn { get; }
        public bool CanTransferOut { get; }
        public string TransferInToolTip { get; }
        public string TransferOutToolTip { get; }

        public bool ShowBottomSeparator { get; }
    }

    /// <summary>
    /// 单个大区（Data Center）卡片展示项。
    /// </summary>
    public sealed class WorldStatusGroupViewModel
    {
        public WorldStatusGroupViewModel(WorldStatusGroup group, bool supportsTransferFlags)
        {
            Name = group.Name;
            RegionName = group.RegionName ?? string.Empty;
            HasRegionName = !string.IsNullOrWhiteSpace(RegionName);
            MetricsToolTip = group.MetricsText ?? string.Empty;
            HasMetricsToolTip = !string.IsNullOrWhiteSpace(MetricsToolTip);
            HasQueueDelay = group.HasQueueDelay;
            QueueDelayToolTip = string.IsNullOrWhiteSpace(group.QueueDelayReason)
                ? "当前登录排队延迟较高"
                : group.QueueDelayReason!;

            var rows = new List<WorldStatusRowViewModel>(group.Worlds.Count);
            for (var i = 0; i < group.Worlds.Count; i++)
            {
                rows.Add(new WorldStatusRowViewModel(
                    group.Worlds[i],
                    supportsTransferFlags,
                    isLastInGroup: i == group.Worlds.Count - 1));
            }

            Worlds = rows;
        }

        public string Name { get; }
        public string RegionName { get; }
        public bool HasRegionName { get; }
        public string MetricsToolTip { get; }
        public bool HasMetricsToolTip { get; }
        public bool HasQueueDelay { get; }
        public string QueueDelayToolTip { get; }
        public IReadOnlyList<WorldStatusRowViewModel> Worlds { get; }
    }

    /// <summary>
    /// 现代模式内置原生服务器状态视图模型：
    /// 负责拉取实时服务器状态（国服官网 / 国际服 is.xivup.com）、30 秒新鲜度缓存、官网说明展示与外部浏览器打开。
    /// </summary>
    public sealed class WorldStatusViewModel : ViewModelBase, IDisposable
    {
        private static readonly TimeSpan CacheFreshnessWindow = TimeSpan.FromSeconds(30);

        private readonly Func<ILauncherSettingsV3> _settingsProvider;
        private readonly Func<IUiDispatcher?> _dispatcherProvider;
        private readonly Func<IShellService> _shellServiceProvider;
        private readonly Func<ClientLanguage, CancellationToken, Task<WorldStatusSnapshot>> _fetcher;

        private readonly object _loadCtsLock = new();
        private CancellationTokenSource? _loadCts;
        private int _loadGeneration;
        private int _disposed;

        private WorldStatusSnapshot? _snapshot;
        private ClientLanguage? _loadedLanguage;
        private DateTimeOffset _lastSuccessfulFetchUtc;

        private bool _isLoading;
        public bool IsLoading
        {
            get => _isLoading;
            private set
            {
                if (SetProperty(ref _isLoading, value))
                {
                    RefreshCommand.NotifyCanExecuteChanged();
                    NotifyStateVisibilityChanged();
                }
            }
        }

        private string _errorMessage = string.Empty;
        public string ErrorMessage
        {
            get => _errorMessage;
            private set
            {
                if (SetProperty(ref _errorMessage, value))
                    NotifyStateVisibilityChanged();
            }
        }

        private string _refreshErrorMessage = string.Empty;
        public string RefreshErrorMessage
        {
            get => _refreshErrorMessage;
            private set
            {
                if (SetProperty(ref _refreshErrorMessage, value))
                    OnPropertyChanged(nameof(HasRefreshError));
            }
        }

        public bool HasRefreshError => !string.IsNullOrEmpty(RefreshErrorMessage);

        public bool HasContent => _snapshot != null;
        public bool IsInitialLoading => IsLoading && !HasContent;
        public bool HasError => !IsLoading && !HasContent && !string.IsNullOrEmpty(ErrorMessage);

        private string _browserUrl = WorldStatusClient.CnBrowserUrl;
        public string BrowserUrl
        {
            get => _browserUrl;
            private set
            {
                if (SetProperty(ref _browserUrl, value))
                    OpenInBrowserCommand.NotifyCanExecuteChanged();
            }
        }

        private bool _supportsTransferFlags = true;
        public bool SupportsTransferFlags
        {
            get => _supportsTransferFlags;
            private set => SetProperty(ref _supportsTransferFlags, value);
        }

        public ObservableCollection<WorldStatusGroupViewModel> Groups { get; } = new();
        public ObservableCollection<WorldServiceBadgeViewModel> GlobalServices { get; } = new();
        public ObservableCollection<string> Announcements { get; } = new();
        public ObservableCollection<string> Footnotes { get; } = new();
        public ObservableCollection<WorldStatusPolicySection> PolicySections { get; } = new();

        public bool HasGlobalServices => GlobalServices.Count > 0;
        public bool HasAnnouncements => Announcements.Count > 0;
        public bool HasFootnotes => Footnotes.Count > 0;
        public bool HasPolicySections => PolicySections.Count > 0;

        public IRelayCommand RefreshCommand { get; }
        public IRelayCommand OpenInBrowserCommand { get; }

        public WorldStatusViewModel(
            Func<ILauncherSettingsV3> settingsProvider,
            Func<IUiDispatcher?> dispatcherProvider,
            Func<IShellService> shellServiceProvider,
            Func<ClientLanguage, CancellationToken, Task<WorldStatusSnapshot>>? fetcher = null)
        {
            _settingsProvider = settingsProvider ?? throw new ArgumentNullException(nameof(settingsProvider));
            _dispatcherProvider = dispatcherProvider ?? throw new ArgumentNullException(nameof(dispatcherProvider));
            _shellServiceProvider = shellServiceProvider ?? throw new ArgumentNullException(nameof(shellServiceProvider));
            _fetcher = fetcher ?? WorldStatusClient.FetchAsync;

            BrowserUrl = WorldStatusClient.GetBrowserUrl(GetCurrentLanguage());

            RefreshCommand = new RelayCommand(() => StartLoad(forceRefresh: true), () => !IsLoading);
            OpenInBrowserCommand = new RelayCommand(OpenInBrowser, () => !string.IsNullOrWhiteSpace(BrowserUrl));
        }

        /// <summary>
        /// 打开服务器状态界面时调用：若尚无数据、语言已变更或缓存超过 30 秒则自动拉取最新状态。
        /// </summary>
        public void OpenOrRefreshIfStale()
        {
            var language = GetCurrentLanguage();
            BrowserUrl = WorldStatusClient.GetBrowserUrl(language);

            var languageChanged = _loadedLanguage.HasValue && _loadedLanguage.Value != language;
            if (languageChanged)
            {
                _snapshot = null;
                _loadedLanguage = null;
                _lastSuccessfulFetchUtc = default;
                ClearCollections();
                NotifyStateVisibilityChanged();
            }

            var isFresh = _snapshot != null
                && !languageChanged
                && (DateTimeOffset.UtcNow - _lastSuccessfulFetchUtc) < CacheFreshnessWindow;

            if (!isFresh)
                StartLoad(forceRefresh: true);
        }

        /// <summary>
        /// 取消当前正在进行的网络请求（如关闭面板时）。
        /// </summary>
        public void CancelPendingLoad()
        {
            Interlocked.Increment(ref _loadGeneration);
            CancelAndDisposeLoadCts();
            if (IsLoading)
                IsLoading = false;
        }

        private void StartLoad(bool forceRefresh)
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;

            var language = GetCurrentLanguage();
            BrowserUrl = WorldStatusClient.GetBrowserUrl(language);

            if (!forceRefresh && _snapshot != null && _loadedLanguage == language)
                return;

            var generation = Interlocked.Increment(ref _loadGeneration);
            var cts = ReplaceLoadCts();

            ErrorMessage = string.Empty;
            RefreshErrorMessage = string.Empty;
            IsLoading = true;

            _ = LoadCoreAsync(language, generation, cts.Token);
        }

        private async Task LoadCoreAsync(ClientLanguage language, int generation, CancellationToken cancellationToken)
        {
            try
            {
                var snapshot = await _fetcher(language, cancellationToken).ConfigureAwait(false);
                if (cancellationToken.IsCancellationRequested || generation != Volatile.Read(ref _loadGeneration))
                    return;

                DispatchToUi(() =>
                {
                    if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                        return;

                    ApplySnapshot(language, snapshot);
                });
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // 新的刷新或关闭视图主动取消
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "读取服务器状态失败");
                if (cancellationToken.IsCancellationRequested || generation != Volatile.Read(ref _loadGeneration))
                    return;

                var message = FormatFriendlyError(ex);
                DispatchToUi(() =>
                {
                    if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                        return;

                    IsLoading = false;
                    if (_snapshot != null)
                        RefreshErrorMessage = message;
                    else
                        ErrorMessage = message;
                });
            }
        }

        private void ApplySnapshot(ClientLanguage language, WorldStatusSnapshot snapshot)
        {
            _snapshot = snapshot;
            _loadedLanguage = language;
            _lastSuccessfulFetchUtc = DateTimeOffset.UtcNow;

            BrowserUrl = snapshot.BrowserUrl;
            SupportsTransferFlags = snapshot.SupportsTransferFlags;

            Groups.Clear();
            foreach (var group in snapshot.Groups)
                Groups.Add(new WorldStatusGroupViewModel(group, snapshot.SupportsTransferFlags));

            GlobalServices.Clear();
            foreach (var service in snapshot.GlobalServices)
                GlobalServices.Add(new WorldServiceBadgeViewModel(service));
            OnPropertyChanged(nameof(HasGlobalServices));

            Announcements.Clear();
            foreach (var line in snapshot.Announcements)
                Announcements.Add(line);
            OnPropertyChanged(nameof(HasAnnouncements));

            Footnotes.Clear();
            foreach (var note in snapshot.Footnotes)
                Footnotes.Add(note);
            OnPropertyChanged(nameof(HasFootnotes));

            PolicySections.Clear();
            foreach (var section in snapshot.PolicySections)
                PolicySections.Add(section);
            OnPropertyChanged(nameof(HasPolicySections));

            ErrorMessage = string.Empty;
            RefreshErrorMessage = string.Empty;
            IsLoading = false;

            NotifyStateVisibilityChanged();
        }

        private void ClearCollections()
        {
            Groups.Clear();
            GlobalServices.Clear();
            Announcements.Clear();
            Footnotes.Clear();
            PolicySections.Clear();
            OnPropertyChanged(nameof(HasGlobalServices));
            OnPropertyChanged(nameof(HasAnnouncements));
            OnPropertyChanged(nameof(HasFootnotes));
            OnPropertyChanged(nameof(HasPolicySections));
        }

        private void NotifyStateVisibilityChanged()
        {
            OnPropertyChanged(nameof(HasContent));
            OnPropertyChanged(nameof(IsInitialLoading));
            OnPropertyChanged(nameof(HasError));
        }

        private void OpenInBrowser()
        {
            if (string.IsNullOrWhiteSpace(BrowserUrl))
                return;

            _shellServiceProvider().OpenUrl(BrowserUrl);
        }

        private ClientLanguage GetCurrentLanguage()
        {
            try
            {
                return _settingsProvider().Language.GetValueOrDefault(ClientLanguage.ChineseSimplified);
            }
            catch
            {
                return ClientLanguage.ChineseSimplified;
            }
        }

        private static string FormatFriendlyError(Exception ex) => ex switch
        {
            TaskCanceledException => "获取服务器状态超时，请检查网络连接后重试，或直接在浏览器中查看。",
            HttpRequestException => "无法连接到服务器状态站点，请检查网络或代理设置后重试，或直接在浏览器中查看。",
            InvalidOperationException => ex.Message,
            _ => $"获取服务器状态失败：{ex.Message}",
        };

        private CancellationTokenSource ReplaceLoadCts()
        {
            var next = new CancellationTokenSource();
            CancellationTokenSource? previous;
            lock (_loadCtsLock)
            {
                previous = _loadCts;
                _loadCts = next;
            }

            if (previous != null)
            {
                try
                {
                    previous.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
                finally
                {
                    previous.Dispose();
                }
            }

            return next;
        }

        private void CancelAndDisposeLoadCts()
        {
            CancellationTokenSource? previous;
            lock (_loadCtsLock)
            {
                previous = _loadCts;
                _loadCts = null;
            }

            if (previous != null)
            {
                try
                {
                    previous.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
                finally
                {
                    previous.Dispose();
                }
            }
        }

        private void DispatchToUi(Action action)
        {
            var dispatcher = _dispatcherProvider();
            if (dispatcher == null)
            {
                action();
                return;
            }

            dispatcher.InvokeAsync(action);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            Interlocked.Increment(ref _loadGeneration);
            CancelAndDisposeLoadCts();
        }
    }
}
