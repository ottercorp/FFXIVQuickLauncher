#nullable enable

using System;
using System.Collections.ObjectModel;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using XIVLauncher.Common.Game;
using XIVLauncher.Services;

namespace XIVLauncher.Windows.ViewModel
{
    /// <summary>
    /// 现代模式“当前活动”下拉面板数据视图模型。
    /// 负责从远程 JSON 拉取活动列表，并按【即将结束 — 正在进行 — 即将开始】规则分组展示。
    /// </summary>
    public sealed class ModernActivitiesViewModel : ViewModelBase, IDisposable
    {
        /// <summary>
        /// 远程活动 JSON 地址占位常量（服务端部署后填入实际 HTTPS 地址即可生效）。
        /// 调试阶段也可通过环境变量 XL_EVENTS_URL 临时指定测试地址。
        /// </summary>
        public const string DefaultEventsFeedUrl = "";

        private static readonly HttpClient SharedHttpClient = new()
        {
            Timeout = TimeSpan.FromSeconds(8),
        };

        private readonly Func<IUiDispatcher?> _dispatcherProvider;
        private readonly Func<string, int?, Task> _openUrlAsync;

        private string? _lastRawJson;
        private int _loadGeneration;
        private int _disposed;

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
        public bool IsEmptyState => !IsLoading && !IsNotConfigured && !HasError && !HasAnyEvents;
        public bool ShowEndingSoonSeparator => HasEndingSoonEvents && (HasOngoingEvents || HasUpcomingEvents);
        public bool ShowOngoingSeparator => HasOngoingEvents && HasUpcomingEvents;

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
                    ClearGroups();
                    ErrorMessage = string.Empty;
                    IsLoading = false;
                    IsNotConfigured = true;
                }).ConfigureAwait(false);
                return;
            }

            await RunOnUiThreadAsync(() =>
            {
                if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                    return;

                IsNotConfigured = false;
                ErrorMessage = string.Empty;
                IsLoading = true;
            }).ConfigureAwait(false);

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, feedUrl);
                request.Headers.TryAddWithoutValidation("Accept", "application/json");

                using var response = await SharedHttpClient.SendAsync(request).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                var rawJson = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                    return;

                var snapshot = ActivityFeedClassifier.ParseAndClassify(rawJson, DateTimeOffset.UtcNow);

                await RunOnUiThreadAsync(() =>
                {
                    if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                        return;

                    _lastRawJson = rawJson;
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
        /// 展开下拉面板时按当前系统时间重算已有活动的倒计时与分组，确保剩余时间始终准确。
        /// </summary>
        public void RecalculateGroupsIfCached()
        {
            if (string.IsNullOrWhiteSpace(_lastRawJson))
                return;

            try
            {
                var snapshot = ActivityFeedClassifier.ParseAndClassify(_lastRawJson, DateTimeOffset.UtcNow);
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
            EndingSoonEvents.Clear();
            foreach (var item in snapshot.EndingSoon)
                EndingSoonEvents.Add(item);

            OngoingEvents.Clear();
            foreach (var item in snapshot.Ongoing)
                OngoingEvents.Add(item);

            UpcomingEvents.Clear();
            foreach (var item in snapshot.Upcoming)
                UpcomingEvents.Add(item);

            NotifyComputedStatesChanged();
        }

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
