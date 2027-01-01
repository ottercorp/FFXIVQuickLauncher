#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using XIVLauncher.Common;
using XIVLauncher.Common.Game;
using XIVLauncher.Services;

namespace XIVLauncher.Windows.ViewModel
{
    /// <summary>
    /// 请求在内置新闻详情界面中打开一篇官网新闻的参数载荷。
    /// </summary>
    public sealed record NewsDetailRequest(
        string NewsId,
        string OriginalUrl,
        string CanonicalUrl,
        string? InitialTitle = null,
        string? InitialSummary = null,
        DateTimeOffset? InitialDate = null,
        int? InitialCategoryCode = null);

    /// <summary>
    /// 现代模式内置原生新闻详情视图模型：
    /// 负责拉取官网新闻正文、解析结构化文档、管理文章/图片有界缓存、文内新闻跳转历史栈与外链浏览器打开。
    /// </summary>
    public sealed class NewsDetailViewModel : ViewModelBase, IDisposable
    {
        private const int MaxCachedArticles = 24;
        private const int MaxCachedImages = 48;

        private readonly Launcher _launcher;
        private readonly Func<IUiDispatcher?> _dispatcherProvider;
        private readonly Func<IShellService> _shellServiceProvider;

        private readonly object _cacheLock = new();
        private readonly Dictionary<string, (NewsDetailData Detail, NewsDocument Document)> _articleCache = new(StringComparer.Ordinal);
        private readonly LinkedList<string> _articleCacheOrder = new();
        private readonly Dictionary<string, byte[]> _imageCache = new(StringComparer.Ordinal);
        private readonly LinkedList<string> _imageCacheOrder = new();
        private readonly SemaphoreSlim _imageDownloadGate = new(4, 4);

        private readonly Stack<NewsDetailRequest> _history = new();
        private readonly object _loadCtsLock = new();
        private CancellationTokenSource? _loadCts;
        private int _loadGeneration;
        private int _disposed;

        private NewsDetailRequest? _currentRequest;
        private string _rootReturnLabel = "返回主页";

        private string _currentNewsId = string.Empty;
        public string CurrentNewsId
        {
            get => _currentNewsId;
            private set => SetProperty(ref _currentNewsId, value);
        }

        private string _title = string.Empty;
        public string Title
        {
            get => _title;
            private set => SetProperty(ref _title, value);
        }

        private string _categoryName = "官方公告";
        public string CategoryName
        {
            get => _categoryName;
            private set => SetProperty(ref _categoryName, value);
        }

        private bool _isMaintenanceCategory;
        public bool IsMaintenanceCategory
        {
            get => _isMaintenanceCategory;
            private set => SetProperty(ref _isMaintenanceCategory, value);
        }

        private string _formattedPublishDate = string.Empty;
        public string FormattedPublishDate
        {
            get => _formattedPublishDate;
            private set => SetProperty(ref _formattedPublishDate, value);
        }

        private string _canonicalUrl = string.Empty;
        public string CanonicalUrl
        {
            get => _canonicalUrl;
            private set
            {
                if (SetProperty(ref _canonicalUrl, value))
                    OpenInBrowserCommand.NotifyCanExecuteChanged();
            }
        }

        private bool _isLoading;
        public bool IsLoading
        {
            get => _isLoading;
            private set
            {
                if (SetProperty(ref _isLoading, value))
                    RefreshCommand.NotifyCanExecuteChanged();
            }
        }

        private bool _hasError;
        public bool HasError
        {
            get => _hasError;
            private set => SetProperty(ref _hasError, value);
        }

        private string _errorMessage = string.Empty;
        public string ErrorMessage
        {
            get => _errorMessage;
            private set => SetProperty(ref _errorMessage, value);
        }

        private bool _hasContent;
        public bool HasContent
        {
            get => _hasContent;
            private set => SetProperty(ref _hasContent, value);
        }

        private bool _showEmptyFallback;
        public bool ShowEmptyFallback
        {
            get => _showEmptyFallback;
            private set => SetProperty(ref _showEmptyFallback, value);
        }

        private bool _canGoBackInHistory;
        public bool CanGoBackInHistory
        {
            get => _canGoBackInHistory;
            private set
            {
                if (SetProperty(ref _canGoBackInHistory, value))
                    OnPropertyChanged(nameof(BackButtonText));
            }
        }

        public string BackButtonText => CanGoBackInHistory ? "返回上一篇" : _rootReturnLabel;

        private NewsDocument? _document;
        public NewsDocument? Document
        {
            get => _document;
            private set => SetProperty(ref _document, value);
        }

        private int _documentRevision;
        /// <summary>
        /// 每次新文章解析就绪后递增，供视图层重建原生阅读视觉树并重置滚动条。
        /// </summary>
        public int DocumentRevision
        {
            get => _documentRevision;
            private set => SetProperty(ref _documentRevision, value);
        }

        public IRelayCommand OpenInBrowserCommand { get; }
        public IRelayCommand RefreshCommand { get; }

        public NewsDetailViewModel(
            Launcher launcher,
            Func<IUiDispatcher?> dispatcherProvider,
            Func<IShellService> shellServiceProvider)
        {
            _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
            _dispatcherProvider = dispatcherProvider ?? throw new ArgumentNullException(nameof(dispatcherProvider));
            _shellServiceProvider = shellServiceProvider ?? throw new ArgumentNullException(nameof(shellServiceProvider));

            OpenInBrowserCommand = new RelayCommand(OpenInBrowser, () => !string.IsNullOrWhiteSpace(CanonicalUrl));
            RefreshCommand = new RelayCommand(RefreshCurrentArticle, () => !IsLoading && _currentRequest != null);
        }

        /// <summary>
        /// 打开一篇新的官网新闻详情；从主页面或公告动态列表进入时会重置文内返回栈。
        /// </summary>
        public void OpenArticle(NewsDetailRequest request, string rootReturnLabel)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            _history.Clear();
            _rootReturnLabel = string.IsNullOrWhiteSpace(rootReturnLabel) ? "返回主页" : rootReturnLabel;
            CanGoBackInHistory = false;
            OnPropertyChanged(nameof(BackButtonText));

            StartOpenArticle(request, forceRefresh: false);
        }

        /// <summary>
        /// 若存在文内跳转历史栈，则弹出并返回上一篇文章；否则返回 false 由外层关闭详情页。
        /// </summary>
        public bool TryGoBackInHistory()
        {
            if (_history.Count == 0)
                return false;

            var previous = _history.Pop();
            CanGoBackInHistory = _history.Count > 0;
            StartOpenArticle(previous, forceRefresh: false);
            return true;
        }

        /// <summary>
        /// 处理正文内任意链接点击：官网新闻链接直接站内原生打开并压入历史栈，其余链接交给系统浏览器。
        /// </summary>
        public void HandleArticleLink(string? url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return;

            var trimmed = url.Trim();
            if (OfficialNewsUrl.TryExtractNewsId(trimmed, out var linkedNewsId))
            {
                if (string.Equals(linkedNewsId, _currentRequest?.NewsId, StringComparison.Ordinal))
                    return;

                if (_currentRequest != null)
                {
                    _history.Push(_currentRequest);
                    CanGoBackInHistory = true;
                }

                var nextRequest = new NewsDetailRequest(
                    linkedNewsId,
                    trimmed,
                    OfficialNewsUrl.BuildCanonicalUrl(linkedNewsId));
                StartOpenArticle(nextRequest, forceRefresh: false);
                return;
            }

            _shellServiceProvider().OpenUrl(trimmed);
        }

        /// <summary>
        /// 强制重新拉取当前文章（忽略内存缓存）。
        /// </summary>
        public void RefreshCurrentArticle()
        {
            if (_currentRequest == null || Volatile.Read(ref _disposed) != 0)
                return;

            StartOpenArticle(_currentRequest, forceRefresh: true);
        }

        /// <summary>
        /// 离开新闻详情页时取消在途加载，避免后台残留回调。
        /// </summary>
        public void CancelPendingLoad()
        {
            Interlocked.Increment(ref _loadGeneration);
            CancelLoadCts();
        }

        /// <summary>
        /// 异步下载正文图片（带并发上限与内存缓存），下载失败时静默返回 null 交由 UI 展示占位降级。
        /// </summary>
        public async Task<byte[]?> DownloadArticleImageAsync(string imageUrl, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(imageUrl) || Volatile.Read(ref _disposed) != 0)
                return null;

            if (TryGetCachedImage(imageUrl, out var cachedBytes))
                return cachedBytes;

            await _imageDownloadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref _disposed) != 0)
                    return null;

                if (TryGetCachedImage(imageUrl, out cachedBytes))
                    return cachedBytes;

                var bytes = await _launcher
                    .DownloadAsLauncher(imageUrl, ClientLanguage.ChineseSimplified, "*/*", cancellationToken)
                    .ConfigureAwait(false);

                if (bytes == null || bytes.Length == 0)
                    return null;

                CacheImage(imageUrl, bytes);
                return bytes;
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "下载新闻正文图片失败: {Url}", imageUrl);
                return null;
            }
            finally
            {
                _imageDownloadGate.Release();
            }
        }

        private void OpenInBrowser()
        {
            var url = !string.IsNullOrWhiteSpace(CanonicalUrl)
                ? CanonicalUrl
                : _currentRequest?.OriginalUrl;

            if (!string.IsNullOrWhiteSpace(url))
                _shellServiceProvider().OpenUrl(url);
        }

        private void StartOpenArticle(NewsDetailRequest request, bool forceRefresh)
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;

            _currentRequest = request;
            CurrentNewsId = request.NewsId;
            CanonicalUrl = request.CanonicalUrl;
            RefreshCommand.NotifyCanExecuteChanged();

            if (!forceRefresh && TryGetCachedArticle(request.NewsId, out var cached))
            {
                CancelPendingLoad();
                ApplyLoadedArticle(request, cached.Detail, cached.Document);
                return;
            }

            Title = !string.IsNullOrWhiteSpace(request.InitialTitle) ? request.InitialTitle! : "正在加载公告...";
            CategoryName = request.InitialCategoryCode.HasValue
                ? NewsDetailData.GetCategoryDisplayName(request.InitialCategoryCode.Value.ToString(CultureInfo.InvariantCulture))
                : "官方公告";
            IsMaintenanceCategory = request.InitialCategoryCode is 8324 or 8325 or 8326 or 8327;
            FormattedPublishDate = request.InitialDate.HasValue && request.InitialDate.Value != default
                ? request.InitialDate.Value.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture)
                : string.Empty;

            HasError = false;
            ErrorMessage = string.Empty;
            ShowEmptyFallback = false;
            HasContent = false;
            Document = null;
            IsLoading = true;

            var generation = Interlocked.Increment(ref _loadGeneration);
            var token = ResetLoadCts();
            _ = LoadArticleCoreAsync(request, generation, token);
        }

        private async Task LoadArticleCoreAsync(NewsDetailRequest request, int generation, CancellationToken cancellationToken)
        {
            try
            {
                var detail = await Headlines.GetNewsDetailAsync(_launcher, request.NewsId, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();

                var document = NewsHtmlParser.Parse(detail.Content);
                CacheArticle(request.NewsId, detail, document);

                if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                    return;

                await RunOnUiThreadAsync(() =>
                {
                    if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                        return;

                    ApplyLoadedArticle(request, detail, document);
                }).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // 用户切换文章或退出详情页导致的预期取消
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "加载官网新闻详情失败 (NewsId={NewsId})", request.NewsId);
                if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                    return;

                await RunOnUiThreadAsync(() =>
                {
                    if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                        return;

                    IsLoading = false;
                    HasContent = false;
                    ShowEmptyFallback = false;
                    HasError = true;
                    ErrorMessage = ex is TaskCanceledException || string.IsNullOrWhiteSpace(ex.Message)
                        ? "无法读取公告正文，请检查网络或点击右上角在浏览器中打开。"
                        : ex.Message;
                }).ConfigureAwait(false);
            }
        }

        private void ApplyLoadedArticle(NewsDetailRequest request, NewsDetailData detail, NewsDocument document)
        {
            IsLoading = false;
            HasError = false;
            ErrorMessage = string.Empty;

            Title = !string.IsNullOrWhiteSpace(detail.Title)
                ? detail.Title.Trim()
                : (!string.IsNullOrWhiteSpace(request.InitialTitle) ? request.InitialTitle! : $"公告 #{request.NewsId}");

            CategoryName = NewsDetailData.GetCategoryDisplayName(detail.CategoryCode);
            IsMaintenanceCategory = detail.IsMaintenanceCategory;
            FormattedPublishDate = detail.PublishDate != default
                ? detail.PublishDate.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture)
                : (request.InitialDate.HasValue && request.InitialDate.Value != default
                    ? request.InitialDate.Value.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture)
                    : string.Empty);

            Document = document;
            ShowEmptyFallback = document.IsEmpty;
            HasContent = !document.IsEmpty;
            DocumentRevision++;
        }

        private bool TryGetCachedArticle(string newsId, out (NewsDetailData Detail, NewsDocument Document) entry)
        {
            lock (_cacheLock)
            {
                return _articleCache.TryGetValue(newsId, out entry);
            }
        }

        private void CacheArticle(string newsId, NewsDetailData detail, NewsDocument document)
        {
            lock (_cacheLock)
            {
                if (_articleCache.ContainsKey(newsId))
                {
                    _articleCache[newsId] = (detail, document);
                    return;
                }

                if (_articleCacheOrder.Count >= MaxCachedArticles && _articleCacheOrder.First != null)
                {
                    var oldestKey = _articleCacheOrder.First.Value;
                    _articleCacheOrder.RemoveFirst();
                    _articleCache.Remove(oldestKey);
                }

                _articleCache[newsId] = (detail, document);
                _articleCacheOrder.AddLast(newsId);
            }
        }

        private bool TryGetCachedImage(string url, out byte[] bytes)
        {
            lock (_cacheLock)
            {
                return _imageCache.TryGetValue(url, out bytes!);
            }
        }

        private void CacheImage(string url, byte[] bytes)
        {
            lock (_cacheLock)
            {
                if (_imageCache.ContainsKey(url))
                {
                    _imageCache[url] = bytes;
                    return;
                }

                if (_imageCacheOrder.Count >= MaxCachedImages && _imageCacheOrder.First != null)
                {
                    var oldestUrl = _imageCacheOrder.First.Value;
                    _imageCacheOrder.RemoveFirst();
                    _imageCache.Remove(oldestUrl);
                }

                _imageCache[url] = bytes;
                _imageCacheOrder.AddLast(url);
            }
        }

        private CancellationToken ResetLoadCts()
        {
            lock (_loadCtsLock)
            {
                CancelLoadCtsLocked();
                _loadCts = new CancellationTokenSource();
                return _loadCts.Token;
            }
        }

        private void CancelLoadCts()
        {
            lock (_loadCtsLock)
            {
                CancelLoadCtsLocked();
            }
        }

        private void CancelLoadCtsLocked()
        {
            if (_loadCts != null)
            {
                try
                {
                    _loadCts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }

                _loadCts.Dispose();
                _loadCts = null;
            }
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
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            CancelPendingLoad();
            _imageDownloadGate.Dispose();
        }
    }
}
