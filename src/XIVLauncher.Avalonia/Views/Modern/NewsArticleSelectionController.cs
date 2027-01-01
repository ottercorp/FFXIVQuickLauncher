#nullable enable

using System;
using System.Collections.Generic;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using XIVLauncher.Common.Game;
using XIVLauncher.Services;

namespace XIVLauncher.Avalonia.Views.Modern
{
    /// <summary>
    /// 记录单个 <see cref="SelectableTextBlock"/> 中某段行内超链接对应的字符区间与目标地址。
    /// </summary>
    internal sealed record NewsInlineLinkRange(int Start, int Length, string Url, string DisplayText)
    {
        public bool Contains(int charIndex) => charIndex >= Start && charIndex < Start + Length;
    }

    /// <summary>
    /// 单个可选择文本块在文章跨段选区中的元数据描述。
    /// </summary>
    internal sealed record NewsSelectableBlockEntry(
        SelectableTextBlock TextBlock,
        string PlainText,
        IReadOnlyList<NewsInlineLinkRange> Links);

    /// <summary>
    /// 正文块级图片的上下文信息，供右键菜单执行“复制图片”和“在浏览器打开原图”。
    /// </summary>
    internal sealed class NewsBlockImageContext
    {
        public NewsBlockImageContext(string sourceUrl, Func<Bitmap?> getLoadedBitmap, bool hasLink)
        {
            SourceUrl = sourceUrl;
            GetLoadedBitmap = getLoadedBitmap;
            HasLink = hasLink;
        }

        public string SourceUrl { get; }
        public Func<Bitmap?> GetLoadedBitmap { get; }
        public bool HasLink { get; }
    }

    /// <summary>
    /// 新闻详情页跨段落选字复制、行内超链接交互与文本/图片右键菜单调度控制器。
    /// </summary>
    internal sealed class NewsArticleSelectionController : IDisposable
    {
        private const double ClickDragThreshold = 4.5;
        private const double AutoScrollEdgeMargin = 36.0;
        private const double AutoScrollStep = 16.0;

        private readonly ScrollViewer _scrollViewer;
        private readonly Control _host;
        private readonly Action<string> _onLinkActivated;
        private readonly Action<NewsInlineLinkRange?> _onTextContextMenuRequested;
        private readonly Action<NewsBlockImageContext> _onImageContextMenuRequested;

        private readonly List<NewsSelectableBlockEntry> _entries = new();
        private readonly DispatcherTimer _autoScrollTimer;

        private bool _isDragging;
        private (int BlockIndex, int CharIndex)? _anchor;
        private (int BlockIndex, int CharIndex)? _active;
        private Point _pressPointInHost;
        private NewsInlineLinkRange? _pressedLink;
        private SelectableTextBlock? _hoveredLinkBlock;
        private Point _lastPointerInScrollViewer;

        private static readonly Cursor HandCursor = new(StandardCursorType.Hand);
        private static readonly Cursor IBeamCursor = new(StandardCursorType.Ibeam);

        public NewsArticleSelectionController(
            ScrollViewer scrollViewer,
            Control host,
            Action<string> onLinkActivated,
            Action<NewsInlineLinkRange?> onTextContextMenuRequested,
            Action<NewsBlockImageContext> onImageContextMenuRequested)
        {
            _scrollViewer = scrollViewer;
            _host = host;
            _onLinkActivated = onLinkActivated;
            _onTextContextMenuRequested = onTextContextMenuRequested;
            _onImageContextMenuRequested = onImageContextMenuRequested;

            _autoScrollTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(24),
            };
            _autoScrollTimer.Tick += AutoScrollTimer_OnTick;

            _host.AddHandler(InputElement.PointerPressedEvent, OnHostPointerPressedTunnel, RoutingStrategies.Tunnel);
            _host.AddHandler(InputElement.PointerMovedEvent, OnHostPointerMovedTunnel, RoutingStrategies.Tunnel);
            _host.AddHandler(InputElement.PointerReleasedEvent, OnHostPointerReleasedTunnel, RoutingStrategies.Tunnel);
            _host.AddHandler(InputElement.PointerCaptureLostEvent, OnHostPointerCaptureLost, RoutingStrategies.Bubble);
            _host.AddHandler(InputElement.PointerExitedEvent, OnHostPointerExited, RoutingStrategies.Bubble);
        }

        public bool HasSelection
        {
            get
            {
                foreach (var entry in _entries)
                {
                    if (entry.TextBlock.SelectionStart != entry.TextBlock.SelectionEnd)
                        return true;
                }

                return false;
            }
        }

        /// <summary>
        /// 重置并注册当前文章全部可选择文本块（按阅读顺序排列）。
        /// </summary>
        public void SetBlocks(IReadOnlyList<NewsSelectableBlockEntry> entries)
        {
            StopDrag(releaseCapture: true);
            ClearHoverState();
            _anchor = null;
            _active = null;
            _entries.Clear();

            foreach (var entry in entries)
            {
                _entries.Add(entry);
                entry.TextBlock.Focusable = false;
                entry.TextBlock.ContextMenu = null;
                entry.TextBlock.ContextFlyout = null;
                entry.TextBlock.Cursor = IBeamCursor;
            }
        }

        public void ClearSelection()
        {
            foreach (var entry in _entries)
                entry.TextBlock.ClearSelection();
        }

        public void SelectAll()
        {
            if (_entries.Count == 0)
                return;

            var lastIndex = _entries.Count - 1;
            var lastLength = GetBlockTextLength(_entries[lastIndex]);
            _anchor = (0, 0);
            _active = (lastIndex, lastLength);
            ApplySelectionRange(_anchor.Value, _active.Value);
        }

        /// <summary>
        /// 汇总所有存在选区的文本块内容并写入系统剪贴板。
        /// </summary>
        public bool CopySelection()
        {
            var text = GetSelectedText();
            if (string.IsNullOrEmpty(text))
                return false;

            try
            {
                AppServices.Clipboard.SetText(text);
                return true;
            }
            catch (Exception ex)
            {
                Serilog.Log.Debug(ex, "复制公告选中文本失败");
                return false;
            }
        }

        public string GetSelectedText()
        {
            if (_entries.Count == 0)
                return string.Empty;

            var builder = new StringBuilder();
            foreach (var entry in _entries)
            {
                var segment = ExtractBlockSelectedText(entry);
                if (string.IsNullOrEmpty(segment))
                    continue;

                if (builder.Length > 0)
                    builder.AppendLine();

                builder.Append(segment);
            }

            return builder.ToString();
        }

        /// <summary>
        /// 处理 Ctrl+C / Cmd+C 与 Ctrl+A / Cmd+A 快捷键。
        /// </summary>
        public bool HandleShortcutKey(KeyEventArgs e)
        {
            var primaryModifier = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
            if (!e.KeyModifiers.HasFlag(primaryModifier))
                return false;

            if (e.Key == Key.C)
            {
                if (!HasSelection)
                    return false;

                CopySelection();
                return true;
            }

            if (e.Key == Key.A)
            {
                if (_entries.Count == 0)
                    return false;

                SelectAll();
                return true;
            }

            return false;
        }

        private void OnHostPointerPressedTunnel(object? sender, PointerPressedEventArgs e)
        {
            var sourceVisual = e.Source as Visual;
            var props = e.GetCurrentPoint(_host).Properties;

            // 右键菜单优先按命中对象区分：图片弹出图片菜单，文本区弹出文本复制菜单（保留现有文本选区不清空）
            if (props.IsRightButtonPressed)
            {
                if (IsButtonOrScrollBar(sourceVisual))
                    return;

                var imageContext = TryFindBlockImageContext(sourceVisual);
                if (imageContext != null)
                {
                    _onImageContextMenuRequested(imageContext);
                    e.Handled = true;
                    return;
                }

                if (_entries.Count > 0)
                {
                    var posInHost = e.GetPosition(_host);
                    HitTestPositionInHost(posInHost, out var hitLinkOnRightClick, out _);
                    _onTextContextMenuRequested(hitLinkOnRightClick);
                    e.Handled = true;
                }

                return;
            }

            if (_entries.Count == 0 || !props.IsLeftButtonPressed)
                return;

            if (IsButtonOrScrollBar(sourceVisual))
                return;

            // 带超链接的图片左键留给图片自身跳转，普通图片点击则允许正常清空选区或继续跨块划选
            var clickedImage = TryFindBlockImageContext(sourceVisual);
            if (clickedImage is { HasLink: true })
                return;

            _host.Focus();
            _pressPointInHost = e.GetPosition(_host);
            _lastPointerInScrollViewer = e.GetPosition(_scrollViewer);

            var hit = HitTestPositionInHost(_pressPointInHost, out var hitLink, out _);
            if (!hit.HasValue)
            {
                ClearSelection();
                _anchor = null;
                _active = null;
                _pressedLink = null;
                return;
            }

            _pressedLink = hitLink;

            if (e.ClickCount >= 3)
            {
                var blockIdx = hit.Value.BlockIndex;
                var len = GetBlockTextLength(_entries[blockIdx]);
                _anchor = (blockIdx, 0);
                _active = (blockIdx, len);
                ApplySelectionRange(_anchor.Value, _active.Value);
                _pressedLink = null;
                e.Handled = true;
                return;
            }

            if (e.ClickCount == 2)
            {
                var (start, end) = FindWordBounds(_entries[hit.Value.BlockIndex], hit.Value.CharIndex);
                _anchor = (hit.Value.BlockIndex, start);
                _active = (hit.Value.BlockIndex, end);
                ApplySelectionRange(_anchor.Value, _active.Value);
                _pressedLink = null;
                e.Handled = true;
                return;
            }

            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && _anchor.HasValue)
            {
                _active = hit.Value;
                ApplySelectionRange(_anchor.Value, _active.Value);
                _pressedLink = null;
                e.Handled = true;
                return;
            }

            ClearSelection();
            _anchor = hit.Value;
            _active = hit.Value;
            _isDragging = true;
            e.Pointer.Capture(_host);
            e.Handled = true;
        }

        private void OnHostPointerMovedTunnel(object? sender, PointerEventArgs e)
        {
            if (_entries.Count == 0)
                return;

            var posInHost = e.GetPosition(_host);
            _lastPointerInScrollViewer = e.GetPosition(_scrollViewer);

            if (!_isDragging)
            {
                var sourceVisual = e.Source as Visual;
                if (IsButtonOrScrollBar(sourceVisual) || TryFindBlockImageContext(sourceVisual) != null)
                {
                    ClearHoverState();
                    return;
                }

                UpdateLinkHover(posInHost);
                return;
            }

            if (!_anchor.HasValue)
                return;

            var hit = HitTestPositionInHost(posInHost, out _, out _);
            if (hit.HasValue)
            {
                _active = hit.Value;
                ApplySelectionRange(_anchor.Value, _active.Value);
            }

            UpdateAutoScrollTimer();
            e.Handled = true;
        }

        private void OnHostPointerReleasedTunnel(object? sender, PointerReleasedEventArgs e)
        {
            if (!_isDragging)
                return;

            var releasePointInHost = e.GetPosition(_host);
            var pressedLink = _pressedLink;
            StopDrag(releaseCapture: true, e.Pointer);

            var dx = releasePointInHost.X - _pressPointInHost.X;
            var dy = releasePointInHost.Y - _pressPointInHost.Y;
            var movedDistance = Math.Sqrt(dx * dx + dy * dy);

            if (movedDistance <= ClickDragThreshold && !HasSelection && pressedLink != null)
            {
                HitTestPositionInHost(releasePointInHost, out var releaseLink, out _);
                if (releaseLink != null && string.Equals(releaseLink.Url, pressedLink.Url, StringComparison.Ordinal))
                {
                    _onLinkActivated(pressedLink.Url);
                }
            }

            e.Handled = true;
        }

        private void OnHostPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
        {
            StopDrag(releaseCapture: false);
        }

        private void OnHostPointerExited(object? sender, PointerEventArgs e)
        {
            if (!_isDragging)
                ClearHoverState();
        }

        private void StopDrag(bool releaseCapture, IPointer? pointer = null)
        {
            _isDragging = false;
            _pressedLink = null;
            _autoScrollTimer.Stop();
            if (releaseCapture && pointer != null && ReferenceEquals(pointer.Captured, _host))
                pointer.Capture(null);
        }

        private void UpdateAutoScrollTimer()
        {
            var viewportHeight = _scrollViewer.Viewport.Height;
            if (viewportHeight <= 0)
            {
                _autoScrollTimer.Stop();
                return;
            }

            var nearTop = _lastPointerInScrollViewer.Y < AutoScrollEdgeMargin && _scrollViewer.Offset.Y > 0;
            var nearBottom = _lastPointerInScrollViewer.Y > viewportHeight - AutoScrollEdgeMargin
                             && _scrollViewer.Offset.Y < Math.Max(0, _scrollViewer.Extent.Height - viewportHeight);

            if (nearTop || nearBottom)
            {
                if (!_autoScrollTimer.IsEnabled)
                    _autoScrollTimer.Start();
            }
            else
            {
                _autoScrollTimer.Stop();
            }
        }

        private void AutoScrollTimer_OnTick(object? sender, EventArgs e)
        {
            if (!_isDragging || !_anchor.HasValue)
            {
                _autoScrollTimer.Stop();
                return;
            }

            var viewportHeight = _scrollViewer.Viewport.Height;
            var maxOffset = Math.Max(0, _scrollViewer.Extent.Height - viewportHeight);
            var currentOffset = _scrollViewer.Offset.Y;
            var nextOffset = currentOffset;

            if (_lastPointerInScrollViewer.Y < AutoScrollEdgeMargin)
                nextOffset = Math.Max(0, currentOffset - AutoScrollStep);
            else if (_lastPointerInScrollViewer.Y > viewportHeight - AutoScrollEdgeMargin)
                nextOffset = Math.Min(maxOffset, currentOffset + AutoScrollStep);

            if (Math.Abs(nextOffset - currentOffset) < 0.5)
            {
                _autoScrollTimer.Stop();
                return;
            }

            _scrollViewer.Offset = new Vector(_scrollViewer.Offset.X, nextOffset);

            var translated = _scrollViewer.TranslatePoint(_lastPointerInScrollViewer, _host);
            if (translated.HasValue)
            {
                var hit = HitTestPositionInHost(translated.Value, out _, out _);
                if (hit.HasValue)
                {
                    _active = hit.Value;
                    ApplySelectionRange(_anchor.Value, _active.Value);
                }
            }
        }

        private void UpdateLinkHover(Point posInHost)
        {
            HitTestPositionInHost(posInHost, out var hoveredLink, out var hoveredBlock);

            if (hoveredLink != null && hoveredBlock != null)
            {
                if (!ReferenceEquals(_hoveredLinkBlock, hoveredBlock))
                    ClearHoverState();

                _hoveredLinkBlock = hoveredBlock;
                hoveredBlock.Cursor = HandCursor;
                var tip = OfficialNewsUrl.TryExtractNewsId(hoveredLink.Url, out _)
                    ? $"在客户端内阅读：{hoveredLink.DisplayText}"
                    : hoveredLink.Url;
                ToolTip.SetTip(hoveredBlock, tip);
            }
            else
            {
                ClearHoverState();
            }
        }

        private void ClearHoverState()
        {
            if (_hoveredLinkBlock != null)
            {
                _hoveredLinkBlock.Cursor = IBeamCursor;
                ToolTip.SetTip(_hoveredLinkBlock, null);
                _hoveredLinkBlock = null;
            }
        }

        private (int BlockIndex, int CharIndex)? HitTestPositionInHost(
            Point posInHost,
            out NewsInlineLinkRange? directLinkHit,
            out SelectableTextBlock? directLinkBlock)
        {
            directLinkHit = null;
            directLinkBlock = null;

            if (_entries.Count == 0)
                return null;

            var firstVisibleIndex = -1;
            var lastVisibleIndex = -1;
            var closestAboveIndex = -1;
            var closestAboveBottom = double.NegativeInfinity;

            for (var i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                var tb = entry.TextBlock;
                if (!tb.IsEffectivelyVisible || tb.Bounds.Width <= 0 || tb.Bounds.Height <= 0)
                    continue;

                var topLeft = tb.TranslatePoint(new Point(0, 0), _host);
                if (!topLeft.HasValue)
                    continue;

                if (firstVisibleIndex < 0)
                    firstVisibleIndex = i;
                lastVisibleIndex = i;

                var rect = new Rect(topLeft.Value, tb.Bounds.Size);
                if (posInHost.Y >= rect.Top && posInHost.Y <= rect.Bottom)
                {
                    var localPoint = new Point(posInHost.X - rect.Left, posInHost.Y - rect.Top);
                    var hitResult = HitTestBlockPoint(entry, localPoint, out var hitLink);
                    if (hitLink != null)
                    {
                        directLinkHit = hitLink;
                        directLinkBlock = tb;
                    }

                    return (i, hitResult);
                }

                if (rect.Bottom < posInHost.Y && rect.Bottom > closestAboveBottom)
                {
                    closestAboveBottom = rect.Bottom;
                    closestAboveIndex = i;
                }
            }

            if (firstVisibleIndex < 0)
                return null;

            if (closestAboveIndex < 0)
                return (firstVisibleIndex, 0);

            if (closestAboveIndex == lastVisibleIndex)
                return (lastVisibleIndex, GetBlockTextLength(_entries[lastVisibleIndex]));

            return (closestAboveIndex, GetBlockTextLength(_entries[closestAboveIndex]));
        }

        private static int HitTestBlockPoint(
            NewsSelectableBlockEntry entry,
            Point localPoint,
            out NewsInlineLinkRange? directLink)
        {
            directLink = null;
            var tb = entry.TextBlock;
            var layout = tb.TextLayout;
            var maxLen = GetBlockTextLength(entry);
            if (layout == null || maxLen == 0)
                return 0;

            var padding = tb.Padding;
            var hitPoint = new Point(
                Math.Max(0, localPoint.X - padding.Left),
                Math.Max(0, localPoint.Y - padding.Top));

            var hit = layout.HitTestPoint(hitPoint);
            var caretIndex = Math.Clamp(hit.CharacterHit.FirstCharacterIndex + hit.CharacterHit.TrailingLength, 0, maxLen);

            if (hit.IsInside && entry.Links.Count > 0)
            {
                var charIndex = hit.TextPosition;
                foreach (var link in entry.Links)
                {
                    if (link.Contains(charIndex))
                    {
                        directLink = link;
                        break;
                    }
                }
            }

            return caretIndex;
        }

        private void ApplySelectionRange((int BlockIndex, int CharIndex) anchor, (int BlockIndex, int CharIndex) active)
        {
            var forward = anchor.BlockIndex < active.BlockIndex
                          || (anchor.BlockIndex == active.BlockIndex && anchor.CharIndex <= active.CharIndex);

            var start = forward ? anchor : active;
            var end = forward ? active : anchor;

            for (var i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                var tb = entry.TextBlock;

                if (i < start.BlockIndex || i > end.BlockIndex)
                {
                    if (tb.SelectionStart != 0 || tb.SelectionEnd != 0)
                        tb.ClearSelection();
                    continue;
                }

                var len = GetBlockTextLength(entry);
                int selStart;
                int selEnd;

                if (start.BlockIndex == end.BlockIndex)
                {
                    selStart = Math.Clamp(start.CharIndex, 0, len);
                    selEnd = Math.Clamp(end.CharIndex, 0, len);
                }
                else if (i == start.BlockIndex)
                {
                    selStart = Math.Clamp(start.CharIndex, 0, len);
                    selEnd = len;
                }
                else if (i == end.BlockIndex)
                {
                    selStart = 0;
                    selEnd = Math.Clamp(end.CharIndex, 0, len);
                }
                else
                {
                    selStart = 0;
                    selEnd = len;
                }

                tb.SelectionStart = selStart;
                tb.SelectionEnd = selEnd;
            }
        }

        private static string ExtractBlockSelectedText(NewsSelectableBlockEntry entry)
        {
            var tb = entry.TextBlock;
            var start = Math.Min(tb.SelectionStart, tb.SelectionEnd);
            var end = Math.Max(tb.SelectionStart, tb.SelectionEnd);
            if (start == end)
                return string.Empty;

            var selected = tb.SelectedText;
            if (string.IsNullOrEmpty(selected) && !string.IsNullOrEmpty(entry.PlainText))
            {
                var clampedStart = Math.Clamp(start, 0, entry.PlainText.Length);
                var clampedEnd = Math.Clamp(end, clampedStart, entry.PlainText.Length);
                selected = entry.PlainText[clampedStart..clampedEnd];
            }

            if (string.IsNullOrEmpty(selected))
                return string.Empty;

            return selected.Replace("\uFFFC", string.Empty, StringComparison.Ordinal);
        }

        private static int GetBlockTextLength(NewsSelectableBlockEntry entry)
        {
            var lines = entry.TextBlock.TextLayout?.TextLines;
            if (lines != null && lines.Count > 0)
            {
                var last = lines[^1];
                return Math.Max(entry.PlainText.Length, last.FirstTextSourceIndex + last.Length);
            }

            return entry.PlainText.Length;
        }

        private static (int Start, int End) FindWordBounds(NewsSelectableBlockEntry entry, int charIndex)
        {
            var text = entry.PlainText;
            if (string.IsNullOrEmpty(text))
                return (0, 0);

            var index = Math.Clamp(charIndex, 0, text.Length - 1);
            var isWordChar = IsWordCharacter(text[index]);
            var start = index;
            var end = index + 1;

            while (start > 0 && IsWordCharacter(text[start - 1]) == isWordChar)
                start--;

            while (end < text.Length && IsWordCharacter(text[end]) == isWordChar)
                end++;

            return (start, end);
        }

        private static bool IsWordCharacter(char ch) =>
            char.IsLetterOrDigit(ch) || ch is '_' or '-' or '/' or ':' or '.' or '?' or '=' or '&';

        private static bool IsButtonOrScrollBar(Visual? source)
        {
            var current = source;
            while (current != null)
            {
                if (current is Button or ScrollBar or Thumb)
                    return true;

                current = current.GetVisualParent();
            }

            return false;
        }

        private static NewsBlockImageContext? TryFindBlockImageContext(Visual? source)
        {
            var current = source;
            while (current != null)
            {
                if (current is Control control && control.Tag is NewsBlockImageContext ctx)
                    return ctx;

                current = current.GetVisualParent();
            }

            return null;
        }

        public void Dispose()
        {
            StopDrag(releaseCapture: false);
            ClearHoverState();
            _host.RemoveHandler(InputElement.PointerPressedEvent, OnHostPointerPressedTunnel);
            _host.RemoveHandler(InputElement.PointerMovedEvent, OnHostPointerMovedTunnel);
            _host.RemoveHandler(InputElement.PointerReleasedEvent, OnHostPointerReleasedTunnel);
            _host.RemoveHandler(InputElement.PointerCaptureLostEvent, OnHostPointerCaptureLost);
            _host.RemoveHandler(InputElement.PointerExitedEvent, OnHostPointerExited);
            _entries.Clear();
        }
    }
}
