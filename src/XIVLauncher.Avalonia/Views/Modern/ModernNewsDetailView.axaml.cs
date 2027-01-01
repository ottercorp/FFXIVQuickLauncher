#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Threading;
using Material.Icons;
using XIVLauncher.Avalonia.Motion;
using XIVLauncher.Services;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views.Modern
{
    /// <summary>
    /// 现代模式内置原生官网新闻详情视图：
    /// 监听 <see cref="NewsDetailViewModel"/> 状态并动态构建原生 Avalonia 排版视觉树，
    /// 同步响应深浅色切换、整篇跨段选字复制、文本与图片分场景右键菜单、文内跳转历史栈与右下角悬浮回到顶部按钮。
    /// </summary>
    public partial class ModernNewsDetailView : UserControl
    {
        private const double ScrollTopShowThreshold = 1.0;

        private MainWindowViewModel? _boundMainViewModel;
        private NewsDetailViewModel? _boundDetailViewModel;
        private CancellationTokenSource? _renderCts;
        private readonly NewsArticleSelectionController _selectionController;
        private readonly DispatcherTimer _copyResetTimer;
        private bool _isScrollTopButtonShown;
        private NewsInlineLinkRange? _contextLinkTarget;
        private NewsBlockImageContext? _contextImageTarget;

        /// <summary>
        /// 当文内历史栈为空且用户点击返回时触发，由宿主退回主页或公告动态页。
        /// </summary>
        public event EventHandler? CloseRequested;

        public ModernNewsDetailView()
        {
            InitializeComponent();

            _selectionController = new NewsArticleSelectionController(
                ArticleScrollViewer,
                ArticleSelectionHost,
                url => _boundDetailViewModel?.HandleArticleLink(url),
                OpenTextContextMenu,
                OpenImageContextMenu);

            _copyResetTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(1600),
            };
            _copyResetTimer.Tick += (_, _) => ResetCopyLinkButtonVisual();

            DataContextChanged += OnDataContextChanged;
            AttachedToVisualTree += OnAttachedToVisualTree;
            DetachedFromVisualTree += OnDetachedFromVisualTree;
        }

        /// <summary>
        /// 响应返回操作（标题栏返回按钮、页内返回按钮或 Esc 键）：
        /// 优先关闭右键菜单 -> 弹出文内历史栈 -> 通知外层关闭详情页。
        /// </summary>
        public bool HandleBackNavigation()
        {
            if (ArticleContextPopup.IsOpen)
            {
                ArticleContextPopup.IsOpen = false;
                return true;
            }

            if (_boundDetailViewModel?.TryGoBackInHistory() == true)
                return true;

            CloseRequested?.Invoke(this, EventArgs.Empty);
            return true;
        }

        /// <summary>
        /// 处理新闻详情页内的键盘快捷键（Ctrl+C 复制跨段选区、Ctrl+A 全选）。
        /// </summary>
        public bool HandleShortcutKey(KeyEventArgs e)
        {
            if (_boundDetailViewModel?.HasContent != true)
                return false;

            return _selectionController.HandleShortcutKey(e);
        }

        /// <summary>
        /// 关闭右键菜单等临时弹层（供外部离开子页时清理）。
        /// </summary>
        public void DismissTransientPopupsImmediate()
        {
            if (ArticleContextPopup.IsOpen)
                ArticleContextPopup.IsOpen = false;

            UpdateScrollToTopVisibility(animate: false);
        }

        private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            SyncLoadingAnimations();
            RebuildArticleBodyIfReady(resetScroll: false);
            UpdateScrollToTopVisibility(animate: false);
        }

        private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            CancelRenderTasks();
            _copyResetTimer.Stop();
            ResetCopyLinkButtonVisual();
            if (ArticleContextPopup.IsOpen)
                ArticleContextPopup.IsOpen = false;
            SetScrollTopButtonVisible(false, animate: false);
            ArticleLoadingSpinner.IsActive = false;
            ModernMotion.SetSpinning(DetailRefreshIcon, isSpinning: false, immediate: true);
        }

        private void OnDataContextChanged(object? sender, EventArgs e)
        {
            if (_boundMainViewModel != null)
                _boundMainViewModel.PropertyChanged -= OnMainViewModelPropertyChanged;
            if (_boundDetailViewModel != null)
                _boundDetailViewModel.PropertyChanged -= OnDetailViewModelPropertyChanged;

            _boundMainViewModel = DataContext as MainWindowViewModel;
            _boundDetailViewModel = _boundMainViewModel?.NewsDetail;

            if (_boundMainViewModel != null)
                _boundMainViewModel.PropertyChanged += OnMainViewModelPropertyChanged;
            if (_boundDetailViewModel != null)
                _boundDetailViewModel.PropertyChanged += OnDetailViewModelPropertyChanged;

            SyncLoadingAnimations();
            RebuildArticleBodyIfReady(resetScroll: true);
            UpdateScrollToTopVisibility(animate: false);
        }

        private void OnMainViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(MainWindowViewModel.IsModernDarkTheme)
                or nameof(MainWindowViewModel.ModernThemeMode))
            {
                RebuildArticleBodyIfReady(resetScroll: false);
            }
        }

        private void OnDetailViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(NewsDetailViewModel.IsLoading))
            {
                SyncLoadingAnimations();
                if (_boundDetailViewModel?.IsLoading == true)
                {
                    if (ArticleContextPopup.IsOpen)
                        ArticleContextPopup.IsOpen = false;
                    CancelRenderTasks();
                    _selectionController.SetBlocks(Array.Empty<NewsSelectableBlockEntry>());
                    ArticleBodyHost.Content = null;
                    SetScrollTopButtonVisible(false, animate: false);
                }
            }
            else if (e.PropertyName == nameof(NewsDetailViewModel.DocumentRevision))
            {
                if (ArticleContextPopup.IsOpen)
                    ArticleContextPopup.IsOpen = false;
                RebuildArticleBodyIfReady(resetScroll: true);
                UpdateScrollToTopVisibility(animate: false);
            }
            else if (e.PropertyName == nameof(NewsDetailViewModel.HasContent))
            {
                UpdateScrollToTopVisibility(animate: false);
            }
        }

        private void SyncLoadingAnimations()
        {
            var isLoading = _boundDetailViewModel?.IsLoading == true;
            var canAnimate = isLoading && !ModernMotion.IsReducedMotion && ModernMotion.IsVisualEffectivelyActive(this);

            ArticleLoadingSpinner.IsActive = canAnimate;
            ModernMotion.SetSpinning(
                DetailRefreshIcon,
                isSpinning: canAnimate,
                degreesPerSecond: 380.0,
                immediate: !canAnimate);
        }

        private void RebuildArticleBodyIfReady(bool resetScroll)
        {
            var detail = _boundDetailViewModel;
            if (detail?.Document == null || detail.Document.IsEmpty)
            {
                CancelRenderTasks();
                _selectionController.SetBlocks(Array.Empty<NewsSelectableBlockEntry>());
                ArticleBodyHost.Content = null;
                return;
            }

            CancelRenderTasks();
            var cts = new CancellationTokenSource();
            _renderCts = cts;

            var isDark = _boundMainViewModel?.IsModernDarkTheme != false;
            var builder = new ModernNewsContentBuilder(
                isDarkTheme: isDark,
                imageDownloader: detail.DownloadArticleImageAsync,
                onLinkActivated: url => detail.HandleArticleLink(url),
                cancellationToken: cts.Token);

            var (bodyContent, bodyBlocks) = builder.BuildDocument(detail.Document);
            ArticleBodyHost.Content = bodyContent;

            var allBlocks = new List<NewsSelectableBlockEntry>(bodyBlocks.Count + 1)
            {
                new(ArticleTitleText, detail.Title ?? string.Empty, Array.Empty<NewsInlineLinkRange>()),
            };
            allBlocks.AddRange(bodyBlocks);
            _selectionController.SetBlocks(allBlocks);

            if (resetScroll)
            {
                ArticleScrollViewer.Offset = default;
                SetScrollTopButtonVisible(false, animate: false);
            }
        }

        private void ArticleScrollViewer_OnScrollChanged(object? sender, ScrollChangedEventArgs e)
        {
            UpdateScrollToTopVisibility(animate: true);
        }

        private void UpdateScrollToTopVisibility(bool animate)
        {
            var shouldShow = _boundDetailViewModel?.HasContent == true
                             && ArticleScrollViewer.Offset.Y > ScrollTopShowThreshold;
            SetScrollTopButtonVisible(shouldShow, animate);
        }

        private void SetScrollTopButtonVisible(bool visible, bool animate)
        {
            if (_isScrollTopButtonShown == visible && ScrollToTopButton.IsVisible == visible)
                return;

            _isScrollTopButtonShown = visible;

            if (!animate || !ModernMotion.IsVisualHostVisible(this))
            {
                ModernMotion.ResetVisualState(ScrollToTopButton, opacity: visible ? 1.0 : 0.0);
                ScrollToTopButton.IsVisible = visible;
                ScrollToTopButton.IsHitTestVisible = visible;
                return;
            }

            if (visible)
            {
                ModernMotion.ShowSurface(
                    ScrollToTopButton,
                    fromTranslateX: 0,
                    fromTranslateY: 8,
                    fromScale: 0.9,
                    duration: ModernMotion.MicroDuration);
            }
            else
            {
                ModernMotion.HideSurface(
                    ScrollToTopButton,
                    toTranslateX: 0,
                    toTranslateY: 8,
                    toScale: 0.9,
                    duration: ModernMotion.FastMicroDuration);
            }
        }

        private void OpenTextContextMenu(NewsInlineLinkRange? hitLink)
        {
            _contextImageTarget = null;
            _contextLinkTarget = hitLink;

            ImageContextMenuGroup.IsVisible = false;
            TextContextMenuGroup.IsVisible = true;
            ContextCopyButton.IsEnabled = _selectionController.HasSelection;
            InlineLinkContextSubGroup.IsVisible = hitLink != null && !string.IsNullOrWhiteSpace(hitLink.Url);

            ReopenContextPopup();
        }

        private void OpenImageContextMenu(NewsBlockImageContext imageContext)
        {
            _contextLinkTarget = null;
            _contextImageTarget = imageContext;

            TextContextMenuGroup.IsVisible = false;
            ImageContextMenuGroup.IsVisible = true;
            ContextCopyImageButton.IsEnabled = imageContext.GetLoadedBitmap() != null;
            ContextOpenImageButton.IsEnabled = !string.IsNullOrWhiteSpace(imageContext.SourceUrl);

            ReopenContextPopup();
        }

        private void ReopenContextPopup()
        {
            if (ArticleContextPopup.IsOpen)
                ArticleContextPopup.IsOpen = false;

            ArticleContextPopup.IsOpen = true;
        }

        private void ArticleContextPopup_OnOpened(object? sender, EventArgs e)
        {
            Dispatcher.UIThread.Post(() => ArticleContextGlass.InvalidateIfGeometryChanged(), DispatcherPriority.Render);
        }

        private void ArticleContextPopup_OnClosed(object? sender, EventArgs e)
        {
            _contextLinkTarget = null;
            _contextImageTarget = null;
        }

        private void ContextCopyButton_OnClick(object? sender, RoutedEventArgs e)
        {
            ArticleContextPopup.IsOpen = false;
            _selectionController.CopySelection();
        }

        private void ContextSelectAllButton_OnClick(object? sender, RoutedEventArgs e)
        {
            ArticleContextPopup.IsOpen = false;
            _selectionController.SelectAll();
        }

        private void ContextCopyLinkButton_OnClick(object? sender, RoutedEventArgs e)
        {
            var url = _contextLinkTarget?.Url;
            ArticleContextPopup.IsOpen = false;
            if (string.IsNullOrWhiteSpace(url))
                return;

            try
            {
                AppServices.Clipboard.SetText(url);
            }
            catch (Exception ex)
            {
                Serilog.Log.Debug(ex, "复制公告内超链接失败");
            }
        }

        private void ContextOpenLinkInBrowserButton_OnClick(object? sender, RoutedEventArgs e)
        {
            var url = _contextLinkTarget?.Url;
            ArticleContextPopup.IsOpen = false;
            if (!string.IsNullOrWhiteSpace(url))
                AppServices.Shell.OpenUrl(url);
        }

        private async void ContextCopyImageButton_OnClick(object? sender, RoutedEventArgs e)
        {
            var bitmap = _contextImageTarget?.GetLoadedBitmap();
            ArticleContextPopup.IsOpen = false;
            if (bitmap == null)
                return;

            try
            {
                var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
                if (clipboard != null)
                    await clipboard.SetBitmapAsync(bitmap).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "复制公告图片到剪贴板失败");
            }
        }

        private void ContextOpenImageInBrowserButton_OnClick(object? sender, RoutedEventArgs e)
        {
            var sourceUrl = _contextImageTarget?.SourceUrl;
            ArticleContextPopup.IsOpen = false;
            if (!string.IsNullOrWhiteSpace(sourceUrl))
                AppServices.Shell.OpenUrl(sourceUrl);
        }

        private void BackButton_OnClick(object? sender, RoutedEventArgs e)
        {
            HandleBackNavigation();
        }

        private void CopyLinkButton_OnClick(object? sender, RoutedEventArgs e)
        {
            var url = _boundDetailViewModel?.CanonicalUrl;
            if (string.IsNullOrWhiteSpace(url))
                return;

            try
            {
                AppServices.Clipboard.SetText(url);
                CopyLinkIcon.Kind = MaterialIconKind.Check;
                CopyLinkIcon[!Material.Icons.Avalonia.MaterialIcon.ForegroundProperty] =
                    new DynamicResourceExtension("ModernDialogSuccessFgBrush");
                ToolTip.SetTip(CopyLinkButton, "已复制官网链接");
                _copyResetTimer.Stop();
                _copyResetTimer.Start();
            }
            catch (Exception ex)
            {
                Serilog.Log.Debug(ex, "复制官网公告链接失败");
            }
        }

        private void ResetCopyLinkButtonVisual()
        {
            _copyResetTimer.Stop();
            CopyLinkIcon.Kind = MaterialIconKind.LinkVariant;
            CopyLinkIcon[!Material.Icons.Avalonia.MaterialIcon.ForegroundProperty] =
                new DynamicResourceExtension("ModernTextSecondaryBrush");
            ToolTip.SetTip(CopyLinkButton, "复制官网链接");
        }

        private void ScrollToTopButton_OnClick(object? sender, RoutedEventArgs e)
        {
            ArticleScrollViewer.Offset = default;
            UpdateScrollToTopVisibility(animate: true);
        }

        private void CancelRenderTasks()
        {
            var previous = Interlocked.Exchange(ref _renderCts, null);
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
    }
}
