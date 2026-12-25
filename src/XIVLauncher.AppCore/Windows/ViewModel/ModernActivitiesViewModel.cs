#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using XIVLauncher.Common.Game;
using XIVLauncher.Common.Util;
using XIVLauncher.Services;

namespace XIVLauncher.Windows.ViewModel
{
    /// <summary>
    /// 现代模式“当前活动”下拉面板数据视图模型。
    /// 负责从远程 JSON 拉取活动列表，并按【正在进行 — 即将结束 — 即将开始】规则分组展示。
    /// </summary>
    public sealed class ModernActivitiesViewModel : ViewModelBase, IDisposable
    {
        /// <summary>
        /// 远程活动 JSON 默认地址（已部署至国服静态资源 CDN）。
        /// 调试阶段可通过环境变量 XL_EVENTS_URL 临时覆盖测试地址。
        /// </summary>
        public const string DefaultEventsFeedUrl = ServerAddress.S3Address + "/xlassets/events.json";

        private static readonly TimeSpan AutoRefreshInterval = TimeSpan.FromMinutes(15);
        private static readonly TimeSpan FailedRetryCooldown = TimeSpan.FromSeconds(30);

        private static readonly HttpClient SharedHttpClient = CreateHttpClient();

        private readonly Func<IUiDispatcher?> _dispatcherProvider;
        private readonly Func<string, int?, Task> _openUrlAsync;

        private string? _lastRawJson;
        private List<ActivityEventItem>? _cachedParsedItems;
        private TimeSpan _cachedEndingSoonWindow = TimeSpan.FromDays(ActivityFeedClassifier.DefaultEndingSoonDays);
        private string? _lastFeedUrl;
        private EntityTagHeaderValue? _lastETag;
        private DateTimeOffset? _lastLoadedAtUtc;
        private DateTimeOffset? _lastAttemptAtUtc;
        private int _loadGeneration;
        private int _disposed;

        private static HttpClient CreateHttpClient()
        {
            var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                ConnectTimeout = TimeSpan.FromSeconds(8),
            };

            var client = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(12),
            };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "XIVLauncherCN");
            return client;
        }

        public ObservableCollection<ClassifiedActivityEvent> EndingSoonEvents { get; } = new();
        public ObservableCollection<ClassifiedActivityEvent> OngoingEvents { get; } = new();
        public ObservableCollection<ClassifiedActivityEvent> UpcomingEvents { get; } = new();

        private bool _isLoading;
        public bool IsLoading
        {
            get => _isLoading;
            private set
            {
                if (SetProperty(ref _isLoading, value))
                    NotifyComputedStatesChanged();
            }
        }

        private bool _isNotConfigured;
        public bool IsNotConfigured
        {
            get => _isNotConfigured;
            private set
            {
                if (SetProperty(ref _isNotConfigured, value))
                    NotifyComputedStatesChanged();
            }
        }

        private string _errorMessage = string.Empty;
        public string ErrorMessage
        {
            get => _errorMessage;
            private set
            {
                if (SetProperty(ref _errorMessage, value))
                    NotifyComputedStatesChanged();
            }
        }

        public bool HasError => !string.IsNullOrEmpty(ErrorMessage);
        public bool HasEndingSoonEvents => EndingSoonEvents.Count > 0;
        public bool HasOngoingEvents => OngoingEvents.Count > 0;
        public bool HasUpcomingEvents => UpcomingEvents.Count > 0;
        public bool HasAnyEvents => HasEndingSoonEvents || HasOngoingEvents || HasUpcomingEvents;
        public bool ShowLoadingState => IsLoading && !HasAnyEvents;
        public bool ShowErrorState => !IsLoading && !IsNotConfigured && HasError && !HasAnyEvents;
        public bool IsEmptyState => !IsLoading && !IsNotConfigured && !HasError && !HasAnyEvents;
        public bool ShowEndingSoonSeparator => HasEndingSoonEvents && HasUpcomingEvents;
        public bool ShowOngoingSeparator => HasOngoingEvents && (HasEndingSoonEvents || HasUpcomingEvents);

        public IAsyncRelayCommand RefreshCommand { get; }
        public IAsyncRelayCommand<ClassifiedActivityEvent?> OpenEventCommand { get; }

        public ModernActivitiesViewModel(
            Func<IUiDispatcher?> dispatcherProvider,
            Func<string, int?, Task> openUrlAsync)
        {
            _dispatcherProvider = dispatcherProvider ?? throw new ArgumentNullException(nameof(dispatcherProvider));
            _openUrlAsync = openUrlAsync ?? throw new ArgumentNullException(nameof(openUrlAsync));

            RefreshCommand = new AsyncRelayCommand(LoadEventsAsync);
            OpenEventCommand = new AsyncRelayCommand<ClassifiedActivityEvent?>(OpenEventAsync);

            IsNotConfigured = string.IsNullOrWhiteSpace(ResolveFeedUrl());
        }

        /// <summary>
        /// 解析当前生效的活动 JSON 数据源地址（优先读取环境变量 XL_EVENTS_URL 便于联调）。
        /// </summary>
        public static string ResolveFeedUrl()
        {
            var envOverride = Environment.GetEnvironmentVariable("XL_EVENTS_URL");
            if (!string.IsNullOrWhiteSpace(envOverride))
                return envOverride.Trim();

            return DefaultEventsFeedUrl;
        }

        /// <summary>
        /// 从远程拉取活动 JSON 并重新计算分组；未部署地址时进入“暂未配置”提示态。
        /// </summary>
        public async Task LoadEventsAsync()
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;

            var generation = Interlocked.Increment(ref _loadGeneration);
            var feedUrl = ResolveFeedUrl();

            if (string.IsNullOrWhiteSpace(feedUrl))
            {
                await RunOnUiThreadAsync(() =>
                {
                    if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                        return;

                    _lastRawJson = null;
                    _cachedParsedItems = null;
                    _lastFeedUrl = null;
                    _lastETag = null;
                    _lastLoadedAtUtc = null;
                    ClearGroups();
                    ErrorMessage = string.Empty;
                    IsLoading = false;
                    IsNotConfigured = true;
                }).ConfigureAwait(false);
                return;
            }

            string? cachedRawJson = null;
            string? cachedFeedUrl = null;
            EntityTagHeaderValue? cachedETag = null;

            await RunOnUiThreadAsync(() =>
            {
                if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                    return;

                _lastAttemptAtUtc = DateTimeOffset.UtcNow;
                cachedRawJson = _lastRawJson;
                cachedFeedUrl = _lastFeedUrl;
                cachedETag = _lastETag;
                IsNotConfigured = false;
                ErrorMessage = string.Empty;
                IsLoading = true;
            }).ConfigureAwait(false);

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, feedUrl);
                request.Headers.TryAddWithoutValidation("Accept", "application/json");
                request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };

                var canUseConditionalCache = !string.IsNullOrWhiteSpace(cachedRawJson)
                    && cachedETag != null
                    && string.Equals(feedUrl, cachedFeedUrl, StringComparison.Ordinal);
                if (canUseConditionalCache)
                {
                    request.Headers.IfNoneMatch.Add(cachedETag!);
                }

                using var response = await SharedHttpClient.SendAsync(request).ConfigureAwait(false);

                string rawJson;
                EntityTagHeaderValue? nextETag;
                if (response.StatusCode == HttpStatusCode.NotModified && canUseConditionalCache)
                {
                    rawJson = cachedRawJson!;
                    nextETag = response.Headers.ETag ?? cachedETag;
                }
                else
                {
                    response.EnsureSuccessStatusCode();
                    rawJson = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    nextETag = response.Headers.ETag;
                }

                if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                    return;

                var nowUtc = DateTimeOffset.UtcNow;
                var (parsedItems, endingSoonWindow) = ActivityFeedClassifier.ParsePayload(rawJson);
                var snapshot = ActivityFeedClassifier.Classify(parsedItems, nowUtc, endingSoonWindow);

                await RunOnUiThreadAsync(() =>
                {
                    if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                        return;

                    _lastRawJson = rawJson;
                    _cachedParsedItems = parsedItems;
                    _cachedEndingSoonWindow = endingSoonWindow;
                    _lastFeedUrl = feedUrl;
                    _lastETag = nextETag;
                    _lastLoadedAtUtc = nowUtc;
                    ApplySnapshot(snapshot);
                    ErrorMessage = string.Empty;
                    IsLoading = false;
                }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "获取远程当前活动列表失败: {FeedUrl}", feedUrl);

                if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                    return;

                await RunOnUiThreadAsync(() =>
                {
                    if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                        return;

                    IsLoading = false;
                    // 若已有缓存数据则保留旧内容仅记录日志，避免短暂抖动清空界面
                    if (!HasAnyEvents)
                    {
                        ErrorMessage = "暂时无法获取活动列表，请稍后重试。";
                    }
                }).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// 展开“当前活动”下拉面板时调用：先按当前时间重算缓存活动倒计时与分组，
        /// 若尚未成功拉取过（且已过失败冷却）或缓存已超出自动刷新周期，则在后台补拉最新列表。
        /// </summary>
        public void OnPopupOpened()
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;

            RecalculateGroupsIfCached();

            if (IsLoading)
                return;

            var nowUtc = DateTimeOffset.UtcNow;
            var shouldFetch = _lastLoadedAtUtc.HasValue
                ? (nowUtc - _lastLoadedAtUtc.Value) >= AutoRefreshInterval
                : (!_lastAttemptAtUtc.HasValue || (nowUtc - _lastAttemptAtUtc.Value) >= FailedRetryCooldown);

            if (shouldFetch)
            {
                _ = LoadEventsAsync();
            }
        }

        /// <summary>
        /// 展开下拉面板时基于内存缓存的结构化活动列表重算倒计时与分组，
        /// 避免重复解析 JSON；仅当结果与当前展示有差异时才更新集合，防止悬停展开反复重建视觉树。
        /// </summary>
        public void RecalculateGroupsIfCached()
        {
            if (_cachedParsedItems == null)
                return;

            try
            {
                var snapshot = ActivityFeedClassifier.Classify(_cachedParsedItems, DateTimeOffset.UtcNow, _cachedEndingSoonWindow);
                ApplySnapshot(snapshot);
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "重新计算缓存活动分组时出错");
            }
        }

        private async Task OpenEventAsync(ClassifiedActivityEvent? item)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Url))
                return;

            await _openUrlAsync(item.Url, item.AppId).ConfigureAwait(false);
        }

        private void ApplySnapshot(ActivityFeedSnapshot snapshot)
        {
            var changed = false;
            changed |= SyncGroupCollection(EndingSoonEvents, snapshot.EndingSoon);
            changed |= SyncGroupCollection(OngoingEvents, snapshot.Ongoing);
            changed |= SyncGroupCollection(UpcomingEvents, snapshot.Upcoming);

            if (changed)
                NotifyComputedStatesChanged();
        }

        private static bool SyncGroupCollection(
            ObservableCollection<ClassifiedActivityEvent> target,
            IReadOnlyList<ClassifiedActivityEvent> source)
        {
            if (target.Count == source.Count)
            {
                var identical = true;
                for (var i = 0; i < source.Count; i++)
                {
                    if (!EventsEqual(target[i], source[i]))
                    {
                        identical = false;
                        break;
                    }
                }

                if (identical)
                    return false;
            }

            target.Clear();
            for (var i = 0; i < source.Count; i++)
                target.Add(source[i]);

            return true;
        }

        private static bool EventsEqual(ClassifiedActivityEvent a, ClassifiedActivityEvent b) =>
            a.Group == b.Group
            && a.AppId == b.AppId
            && a.StartTimeUtc == b.StartTimeUtc
            && a.EndTimeUtc == b.EndTimeUtc
            && string.Equals(a.Title, b.Title, StringComparison.Ordinal)
            && string.Equals(a.Url, b.Url, StringComparison.Ordinal)
            && string.Equals(a.TimeHintText, b.TimeHintText, StringComparison.Ordinal)
            && string.Equals(a.DateRangeText, b.DateRangeText, StringComparison.Ordinal);

        private void ClearGroups()
        {
            EndingSoonEvents.Clear();
            OngoingEvents.Clear();
            UpcomingEvents.Clear();
            NotifyComputedStatesChanged();
        }

        private void NotifyComputedStatesChanged()
        {
            OnPropertyChanged(nameof(HasError));
            OnPropertyChanged(nameof(HasEndingSoonEvents));
            OnPropertyChanged(nameof(HasOngoingEvents));
            OnPropertyChanged(nameof(HasUpcomingEvents));
            OnPropertyChanged(nameof(HasAnyEvents));
            OnPropertyChanged(nameof(ShowLoadingState));
            OnPropertyChanged(nameof(ShowErrorState));
            OnPropertyChanged(nameof(IsEmptyState));
            OnPropertyChanged(nameof(ShowEndingSoonSeparator));
            OnPropertyChanged(nameof(ShowOngoingSeparator));
        }

        private Task RunOnUiThreadAsync(Action action)
        {
            var dispatcher = _dispatcherProvider();
            if (dispatcher == null || dispatcher.CheckAccess())
            {
                action();
                return Task.CompletedTask;
            }

            return dispatcher.InvokeAsync(action);
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _disposed, 1);
        }
    }
}
