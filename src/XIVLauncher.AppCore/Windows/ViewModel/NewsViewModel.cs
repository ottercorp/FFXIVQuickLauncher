#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using CheapLoc;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using XIVLauncher.Common;
using XIVLauncher.Common.Game;
using XIVLauncher.Services;
using XIVLauncher.Settings;

namespace XIVLauncher.Windows.ViewModel
{
    public sealed class BannerDotViewModel : ViewModelBase
    {
        public BannerDotViewModel(int index, bool isActive = false)
        {
            Index = index;
            _isActive = isActive;
        }

        public int Index { get; }

        private bool _isActive;
        public bool IsActive
        {
            get => _isActive;
            set => SetProperty(ref _isActive, value);
        }
    }

    /// <summary>
    /// 现代模式精选活动横幅卡片数据项。
    /// </summary>
    public sealed class BannerCardViewModel : ViewModelBase
    {
        public BannerCardViewModel(string title, Uri? link, byte[]? imageBytes)
        {
            Title = title;
            Link = link;
            ImageBytes = imageBytes;
        }

        public string Title { get; }
        public Uri? Link { get; }
        public byte[]? ImageBytes { get; }
    }

    /// <summary>
    /// 现代模式公告动态列表项（含封面图、标题、简述与格式化发布日期）。
    /// </summary>
    public sealed class ModernNewsItemViewModel : ViewModelBase
    {
        public ModernNewsItemViewModel(News model)
        {
            Model = model;
            Title = model.Title ?? string.Empty;
            Summary = string.IsNullOrWhiteSpace(model.Summary) ? Title : model.Summary.Trim();
            FormattedDate = model.Date != default ? model.Date.ToString("yyyy/MM/dd") : string.Empty;
        }

        public News Model { get; }
        public string Title { get; }
        public string Summary { get; }
        public string FormattedDate { get; }

        private byte[]? _coverImageBytes;
        public byte[]? CoverImageBytes
        {
            get => _coverImageBytes;
            set => SetProperty(ref _coverImageBytes, value);
        }
    }

    public sealed class NewsViewModel : ViewModelBase, IDisposable
    {
        private static readonly TimeSpan BannerRotationInterval = TimeSpan.FromSeconds(5);

        private readonly Launcher _launcher;
        private readonly Func<ILauncherSettingsV3> _settingsProvider;
        private readonly Func<IUiDispatcher?> _dispatcherProvider;
        private readonly Func<IShellService> _shellServiceProvider;

        private readonly object _rotationLock = new();
        private CancellationTokenSource? _rotationCts;
        private bool _isRotationPaused;
        private bool _isNoticeRotationPaused;
        private int _noticeCount;
        private int _disposed;
        private int _loadGeneration;

        private Headlines? _headlines;
        private IReadOnlyList<Banner> _banners = Array.Empty<Banner>();
        private byte[]?[] _bannerImages = Array.Empty<byte[]?>();
        private int _currentBannerIndex;
        private int _currentNoticeIndex;

        public ObservableCollection<BannerDotViewModel> BannerDots { get; } = new();
        public ObservableCollection<News> NewsItems { get; } = new();
        public ObservableCollection<ModernNewsItemViewModel> ModernNewsItems { get; } = new();

        public int LastBannerDirection { get; private set; } = 1;
        public int LastNoticeDirection { get; private set; } = 1;

        private int _bannerRevision;
        /// <summary>
        /// 每次活动横幅的图片与标题完成原子同步后递增，便于现代模式执行整页一体化切换动效。
        /// </summary>
        public int BannerRevision
        {
            get => _bannerRevision;
            private set => SetProperty(ref _bannerRevision, value);
        }

        private byte[]? _currentBannerImageBytes;
        public byte[]? CurrentBannerImageBytes
        {
            get => _currentBannerImageBytes;
            private set => SetProperty(ref _currentBannerImageBytes, value);
        }

        private string _currentBannerTitle = string.Empty;
        public string CurrentBannerTitle
        {
            get => _currentBannerTitle;
            private set => SetProperty(ref _currentBannerTitle, value);
        }

        private string _bannerCounterText = string.Empty;
        public string BannerCounterText
        {
            get => _bannerCounterText;
            private set => SetProperty(ref _bannerCounterText, value);
        }

        private BannerCardViewModel? _featuredBanner0;
        public BannerCardViewModel? FeaturedBanner0
        {
            get => _featuredBanner0;
            private set => SetProperty(ref _featuredBanner0, value);
        }

        private BannerCardViewModel? _featuredBanner1;
        public BannerCardViewModel? FeaturedBanner1
        {
            get => _featuredBanner1;
            private set => SetProperty(ref _featuredBanner1, value);
        }

        private BannerCardViewModel? _featuredBanner2;
        public BannerCardViewModel? FeaturedBanner2
        {
            get => _featuredBanner2;
            private set => SetProperty(ref _featuredBanner2, value);
        }

        private BannerCardViewModel? _featuredBanner3;
        public BannerCardViewModel? FeaturedBanner3
        {
            get => _featuredBanner3;
            private set => SetProperty(ref _featuredBanner3, value);
        }

        private BannerCardViewModel? _featuredBanner4;
        public BannerCardViewModel? FeaturedBanner4
        {
            get => _featuredBanner4;
            private set => SetProperty(ref _featuredBanner4, value);
        }

        private BannerCardViewModel? _featuredBanner5;
        public BannerCardViewModel? FeaturedBanner5
        {
            get => _featuredBanner5;
            private set => SetProperty(ref _featuredBanner5, value);
        }

        private News? _currentNotice;
        public News? CurrentNotice
        {
            get => _currentNotice;
            private set
            {
                if (SetProperty(ref _currentNotice, value))
                    OnPropertyChanged(nameof(CurrentNoticeTitle));
            }
        }

        public string CurrentNoticeTitle => CurrentNotice?.Title ?? Loc.Localize("NewsLoading", "Loading...");

        private News? _selectedNews;
        public News? SelectedNews
        {
            get => _selectedNews;
            set => SetProperty(ref _selectedNews, value);
        }

        public IRelayCommand PauseRotationCommand { get; }
        public IRelayCommand ResumeRotationCommand { get; }
        public IRelayCommand PauseNoticeRotationCommand { get; }
        public IRelayCommand ResumeNoticeRotationCommand { get; }
        public IRelayCommand<BannerDotViewModel?> SelectBannerCommand { get; }
        public IRelayCommand PrevBannerCommand { get; }
        public IRelayCommand NextBannerCommand { get; }
        public IRelayCommand OpenBannerCommand { get; }
        public IRelayCommand<BannerCardViewModel?> OpenBannerItemCommand { get; }
        public IRelayCommand<News?> OpenNewsCommand { get; }
        public IRelayCommand PrevNoticeCommand { get; }
        public IRelayCommand NextNoticeCommand { get; }
        public IRelayCommand OpenCurrentNoticeCommand { get; }

        public NewsViewModel(
            Launcher launcher,
            Func<ILauncherSettingsV3> settingsProvider,
            Func<IUiDispatcher?> dispatcherProvider,
            Func<IShellService> shellServiceProvider)
        {
            _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
            _settingsProvider = settingsProvider ?? throw new ArgumentNullException(nameof(settingsProvider));
            _dispatcherProvider = dispatcherProvider ?? throw new ArgumentNullException(nameof(dispatcherProvider));
            _shellServiceProvider = shellServiceProvider ?? throw new ArgumentNullException(nameof(shellServiceProvider));

            PauseRotationCommand = new RelayCommand(PauseRotation);
            ResumeRotationCommand = new RelayCommand(ResumeRotation);
            PauseNoticeRotationCommand = new RelayCommand(PauseNoticeRotation);
            ResumeNoticeRotationCommand = new RelayCommand(ResumeNoticeRotation);
            SelectBannerCommand = new RelayCommand<BannerDotViewModel?>(SelectBanner);
            PrevBannerCommand = new RelayCommand(SelectPreviousBanner);
            NextBannerCommand = new RelayCommand(SelectNextBanner);
            OpenBannerCommand = new RelayCommand(OpenBanner);
            OpenBannerItemCommand = new RelayCommand<BannerCardViewModel?>(OpenBannerItem);
            OpenNewsCommand = new RelayCommand<News?>(OpenNews);
            PrevNoticeCommand = new RelayCommand(SelectPreviousNotice);
            NextNoticeCommand = new RelayCommand(SelectNextNotice);
            OpenCurrentNoticeCommand = new RelayCommand(() => OpenNews(CurrentNotice));

            var loadingNotice = new News
            {
                Title = Loc.Localize("NewsLoading", "Loading..."),
                Tag = "DlError"
            };
            NewsItems.Add(loadingNotice);
            CurrentNotice = loadingNotice;
        }

        public async Task LoadHeadlinesAsync()
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;

            var generation = Interlocked.Increment(ref _loadGeneration);
            StopRotationLoop();

            try
            {
                var settings = _settingsProvider();
                var language = settings.Language.GetValueOrDefault(ClientLanguage.ChineseSimplified);
                var forceNa = settings.ForceNorthAmerica.GetValueOrDefault(false);

                var headlines = await Headlines.GetNews(_launcher, language, forceNa).ConfigureAwait(false);
                if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                    return;

                var banners = headlines?.Banner ?? Array.Empty<Banner>();
                var bannerImages = new byte[]?[banners.Length];

                for (var i = 0; i < banners.Length; i++)
                {
                    if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                        return;

                    var bannerUri = banners[i]?.LsbBanner;
                    if (bannerUri != null)
                    {
                        bannerImages[i] = await _launcher
                            .DownloadAsLauncher(bannerUri.ToString(), language)
                            .ConfigureAwait(false);
                    }
                }

                if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                    return;

                await RunOnUiThreadAsync(() =>
                {
                    if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                        return;

                    _headlines = headlines;
                    _banners = banners;
                    _bannerImages = bannerImages;
                    _currentBannerIndex = 0;

                    BannerDots.Clear();
                    for (var i = 0; i < banners.Length; i++)
                    {
                        BannerDots.Add(new BannerDotViewModel(i, isActive: i == 0));
                    }

                    CurrentBannerImageBytes = bannerImages.Length > 0 ? bannerImages[0] : null;
                    CurrentBannerTitle = banners.Length > 0 ? banners[0]?.Title ?? string.Empty : string.Empty;
                    BannerCounterText = banners.Length > 0 ? $"1 / {banners.Length}" : string.Empty;
                    LastBannerDirection = 1;
                    BannerRevision++;

                    // 同步更新现代模式公告页顶部的 6 格不规则精选活动网格
                    BannerCardViewModel? BuildBannerCard(int idx) =>
                        idx < banners.Length
                            ? new BannerCardViewModel(banners[idx]?.Title ?? string.Empty, banners[idx]?.Link, bannerImages[idx])
                            : null;

                    FeaturedBanner0 = BuildBannerCard(0);
                    FeaturedBanner1 = BuildBannerCard(1);
                    FeaturedBanner2 = BuildBannerCard(2);
                    FeaturedBanner3 = BuildBannerCard(3);
                    FeaturedBanner4 = BuildBannerCard(4);
                    FeaturedBanner5 = BuildBannerCard(5);

                    NewsItems.Clear();
                    ModernNewsItems.Clear();
                    var modernItemsToLoad = new List<ModernNewsItemViewModel>();
                    if (headlines?.News != null)
                    {
                        foreach (var item in headlines.News)
                        {
                            NewsItems.Add(item);
                            var modernItem = new ModernNewsItemViewModel(item);
                            ModernNewsItems.Add(modernItem);
                            modernItemsToLoad.Add(modernItem);
                        }
                    }

                    Volatile.Write(ref _noticeCount, NewsItems.Count);
                    ApplyNoticeSelection(0);

                    if (modernItemsToLoad.Count > 0)
                    {
                        _ = LoadNewsCoversAsync(modernItemsToLoad, language, generation);
                    }
                }).ConfigureAwait(false);

                if (generation == Volatile.Read(ref _loadGeneration))
                {
                    StartRotationLoop();
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Could not get news");
                if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                    return;

                await RunOnUiThreadAsync(() =>
                {
                    if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                        return;

                    _headlines = null;
                    CurrentBannerTitle = string.Empty;
                    FeaturedBanner0 = null;
                    FeaturedBanner1 = null;
                    FeaturedBanner2 = null;
                    FeaturedBanner3 = null;
                    FeaturedBanner4 = null;
                    FeaturedBanner5 = null;
                    NewsItems.Clear();
                    ModernNewsItems.Clear();
                    var failedNotice = new News
                    {
                        Title = Loc.Localize("NewsDlFailed", "Could not download news data."),
                        Tag = "DlError"
                    };
                    NewsItems.Add(failedNotice);
                    ModernNewsItems.Add(new ModernNewsItemViewModel(failedNotice));
                    Volatile.Write(ref _noticeCount, NewsItems.Count);
                    ApplyNoticeSelection(0);
                }).ConfigureAwait(false);
            }
        }

        public void PauseRotation()
        {
            Volatile.Write(ref _isRotationPaused, true);
        }

        public void ResumeRotation()
        {
            Volatile.Write(ref _isRotationPaused, false);
        }

        public void PauseNoticeRotation()
        {
            Volatile.Write(ref _isNoticeRotationPaused, true);
        }

        public void ResumeNoticeRotation()
        {
            Volatile.Write(ref _isNoticeRotationPaused, false);
        }

        public void SelectBanner(BannerDotViewModel? dot)
        {
            if (dot == null)
                return;

            SelectBannerByIndex(dot.Index);
        }

        public void SelectBannerByIndex(int index)
        {
            if (index < 0 || index >= _bannerImages.Length)
                return;

            LastBannerDirection = index >= _currentBannerIndex ? 1 : -1;
            ApplyBannerSelection(index);
        }

        private void SelectPreviousBanner()
        {
            if (_bannerImages.Length <= 1)
                return;

            LastBannerDirection = -1;
            var prev = (_currentBannerIndex - 1 + _bannerImages.Length) % _bannerImages.Length;
            ApplyBannerSelection(prev);
        }

        private void SelectNextBanner()
        {
            if (_bannerImages.Length <= 1)
                return;

            LastBannerDirection = 1;
            var next = (_currentBannerIndex + 1) % _bannerImages.Length;
            ApplyBannerSelection(next);
        }

        private void SelectPreviousNotice()
        {
            if (NewsItems.Count <= 1)
                return;

            LastNoticeDirection = -1;
            var prev = (_currentNoticeIndex - 1 + NewsItems.Count) % NewsItems.Count;
            ApplyNoticeSelection(prev);
        }

        private void SelectNextNotice()
        {
            if (NewsItems.Count <= 1)
                return;

            LastNoticeDirection = 1;
            var next = (_currentNoticeIndex + 1) % NewsItems.Count;
            ApplyNoticeSelection(next);
        }

        private void ApplyNoticeSelection(int index)
        {
            if (NewsItems.Count == 0)
            {
                _currentNoticeIndex = 0;
                CurrentNotice = null;
                return;
            }

            _currentNoticeIndex = Math.Clamp(index, 0, NewsItems.Count - 1);
            CurrentNotice = NewsItems[_currentNoticeIndex];
        }

        private void ApplyBannerSelection(int index)
        {
            _currentBannerIndex = index;

            for (var i = 0; i < BannerDots.Count; i++)
            {
                BannerDots[i].IsActive = i == index;
            }

            CurrentBannerImageBytes = _bannerImages[index];
            CurrentBannerTitle = index < _banners.Count ? _banners[index]?.Title ?? string.Empty : string.Empty;
            BannerCounterText = _bannerImages.Length > 0 ? $"{index + 1} / {_bannerImages.Length}" : string.Empty;
            BannerRevision++;
        }

        private async Task LoadNewsCoversAsync(List<ModernNewsItemViewModel> items, ClientLanguage language, int generation)
        {
            // 后台并发拉取公告封面图，不阻塞新闻列表首屏渲染
            using var semaphore = new SemaphoreSlim(4);
            var tasks = new List<Task>(items.Count);

            foreach (var item in items)
            {
                var uri = item.Model.HomeImagePath;
                if (uri == null)
                    continue;

                tasks.Add(Task.Run(async () =>
                {
                    await semaphore.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                            return;

                        var bytes = await _launcher.DownloadAsLauncher(uri.ToString(), language).ConfigureAwait(false);
                        if (bytes == null || bytes.Length == 0)
                            return;

                        if (Volatile.Read(ref _disposed) != 0 || generation != Volatile.Read(ref _loadGeneration))
                            return;

                        await RunOnUiThreadAsync(() =>
                        {
                            if (Volatile.Read(ref _disposed) == 0 && generation == Volatile.Read(ref _loadGeneration))
                                item.CoverImageBytes = bytes;
                        }).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        Log.Debug(ex, "下载公告封面失败: {Url}", uri);
                    }
                    finally
                    {
                        semaphore.Release();
                    }
                }));
            }

            try
            {
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "批量下载公告封面出现异常");
            }
        }

        private void OpenBannerItem(BannerCardViewModel? card)
        {
            var url = card?.Link?.ToString();
            if (!string.IsNullOrEmpty(url))
            {
                _shellServiceProvider().OpenUrl(url);
            }
        }

        private void OpenBanner()
        {
            if (_headlines == null || _currentBannerIndex < 0 || _currentBannerIndex >= _banners.Count)
                return;

            var url = _banners[_currentBannerIndex]?.Link?.ToString();
            if (!string.IsNullOrEmpty(url))
            {
                _shellServiceProvider().OpenUrl(url);
            }
        }

        private void OpenNews(News? item)
        {
            if (_headlines == null)
                return;

            var target = item ?? SelectedNews;
            if (target == null || string.IsNullOrEmpty(target.Id) || string.IsNullOrEmpty(target.Url))
                return;

            _shellServiceProvider().OpenUrl(target.Url);
        }

        private void StartRotationLoop()
        {
            CancellationToken token;
            lock (_rotationLock)
            {
                StopRotationLoopLocked();
                if (Volatile.Read(ref _disposed) != 0 || (_bannerImages.Length <= 1 && Volatile.Read(ref _noticeCount) <= 1))
                    return;

                _rotationCts = new CancellationTokenSource();
                token = _rotationCts.Token;
            }

            _ = RunRotationLoopAsync(token);
        }

        private void StopRotationLoop()
        {
            lock (_rotationLock)
            {
                StopRotationLoopLocked();
            }
        }

        private void StopRotationLoopLocked()
        {
            if (_rotationCts != null)
            {
                try
                {
                    _rotationCts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }

                _rotationCts.Dispose();
                _rotationCts = null;
            }
        }

        private async Task RunRotationLoopAsync(CancellationToken token)
        {
            try
            {
                using var timer = new PeriodicTimer(BannerRotationInterval);
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                {
                    var pauseBanner = Volatile.Read(ref _isRotationPaused);
                    var pauseNotice = Volatile.Read(ref _isNoticeRotationPaused);
                    if (pauseBanner && pauseNotice)
                        continue;

                    await RunOnUiThreadAsync(() =>
                    {
                        if (token.IsCancellationRequested)
                            return;

                        if (!Volatile.Read(ref _isRotationPaused) && _bannerImages.Length > 1)
                        {
                            LastBannerDirection = 1;
                            var nextBannerIndex = (_currentBannerIndex + 1) % _bannerImages.Length;
                            ApplyBannerSelection(nextBannerIndex);
                        }

                        // 现代模式左上角公告栏与右下角活动卡片保持相同轮换频率
                        if (!Volatile.Read(ref _isNoticeRotationPaused) && NewsItems.Count > 1)
                        {
                            LastNoticeDirection = 1;
                            var nextNoticeIndex = (_currentNoticeIndex + 1) % NewsItems.Count;
                            ApplyNoticeSelection(nextNoticeIndex);
                        }
                    }).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // Expected when reloading headlines or disposing the view model.
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error in banner rotation loop");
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

            StopRotationLoop();
        }
    }
}
