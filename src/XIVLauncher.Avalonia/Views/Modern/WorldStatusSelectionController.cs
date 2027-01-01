#nullable enable

using System;
using System.Collections.Generic;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using XIVLauncher.Services;

namespace XIVLauncher.Avalonia.Views.Modern
{
    /// <summary>
    /// 服务器状态页跨列/跨段框选文本复制控制器：
    /// 自动按视觉树阅读顺序收集页面内全部 <see cref="SelectableTextBlock"/>，支持多列大区卡片与底部说明区的
    /// 2D 精准命中、拖拽跨块框选、边缘自动滚动、双击选词、三击选行、Ctrl+C 复制、Ctrl+A 全选与右键菜单。
    /// </summary>
    internal sealed class WorldStatusSelectionController : IDisposable
    {
        private const double AutoScrollEdgeMargin = 36.0;
        private const double AutoScrollStep = 16.0;

        private readonly ScrollViewer _scrollViewer;
        private readonly Control _host;
        private readonly Action _onContextMenuRequested;

        private readonly List<SelectableTextBlock> _blocks = new();
        private readonly DispatcherTimer _autoScrollTimer;

        private bool _isDragging;
        private (int BlockIndex, int CharIndex)? _anchor;
        private (int BlockIndex, int CharIndex)? _active;
        private Point _lastPointerInScrollViewer;

        private static readonly Cursor IBeamCursor = new(StandardCursorType.Ibeam);

        public WorldStatusSelectionController(
            ScrollViewer scrollViewer,
            Control host,
            Action onContextMenuRequested)
        {
            _scrollViewer = scrollViewer;
            _host = host;
            _onContextMenuRequested = onContextMenuRequested;

            _autoScrollTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(24),
            };
            _autoScrollTimer.Tick += AutoScrollTimer_OnTick;

            _host.AddHandler(InputElement.PointerPressedEvent, OnHostPointerPressedTunnel, RoutingStrategies.Tunnel);
            _host.AddHandler(InputElement.PointerMovedEvent, OnHostPointerMovedTunnel, RoutingStrategies.Tunnel);
            _host.AddHandler(InputElement.PointerReleasedEvent, OnHostPointerReleasedTunnel, RoutingStrategies.Tunnel);
            _host.AddHandler(InputElement.PointerCaptureLostEvent, OnHostPointerCaptureLost, RoutingStrategies.Bubble);
        }

        public bool HasSelection
        {
            get
            {
                RefreshBlocks();
                foreach (var tb in _blocks)
                {
                    if (tb.SelectionStart != tb.SelectionEnd)
                        return true;
                }

                return false;
            }
        }

        public void ClearSelection()
        {
            StopDrag(releaseCapture: true);
            _anchor = null;
            _active = null;
            RefreshBlocks();
            foreach (var tb in _blocks)
                tb.ClearSelection();
        }

        public void SelectAll()
        {
            RefreshBlocks();
            if (_blocks.Count == 0)
                return;

            var lastIndex = _blocks.Count - 1;
            var lastLength = GetBlockTextLength(_blocks[lastIndex]);
            _anchor = (0, 0);
            _active = (lastIndex, lastLength);
            ApplySelectionRange(_anchor.Value, _active.Value);
        }

        /// <summary>
        /// 汇总全部选中文本块并写入系统剪贴板。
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
                Serilog.Log.Debug(ex, "复制服务器状态页选中文本失败");
                return false;
            }
        }

        public string GetSelectedText()
        {
            RefreshBlocks();
            if (_blocks.Count == 0)
                return string.Empty;

            var builder = new StringBuilder();
            foreach (var tb in _blocks)
            {
                var segment = ExtractBlockSelectedText(tb);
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
                RefreshBlocks();
                if (_blocks.Count == 0)
                    return false;

                SelectAll();
                return true;
            }

            return false;
        }

        private void RefreshBlocks()
        {
            _blocks.Clear();
            CollectVisibleSelectableBlocks(_host, _blocks);

            foreach (var tb in _blocks)
            {
                tb.Focusable = false;
                tb.ContextMenu = null;
                tb.ContextFlyout = null;
                tb.Cursor = IBeamCursor;
            }
        }

        private static void CollectVisibleSelectableBlocks(Visual root, List<SelectableTextBlock> target)
        {
            foreach (var child in root.GetVisualChildren())
            {
                if (child is not Visual visual || !visual.IsVisible)
                    continue;

                if (visual is SelectableTextBlock tb)
                {
                    if (!string.IsNullOrEmpty(tb.Text))
                        target.Add(tb);
                    continue;
                }

                CollectVisibleSelectableBlocks(visual, target);
            }
        }

        private void OnHostPointerPressedTunnel(object? sender, PointerPressedEventArgs e)
        {
            var sourceVisual = e.Source as Visual;
            var props = e.GetCurrentPoint(_host).Properties;

            if (IsButtonOrScrollBar(sourceVisual))
                return;

            RefreshBlocks();
            if (_blocks.Count == 0)
                return;

            if (props.IsRightButtonPressed)
            {
                _onContextMenuRequested();
                e.Handled = true;
                return;
            }

            if (!props.IsLeftButtonPressed)
                return;

            _host.Focus();
            var posInHost = e.GetPosition(_host);
            _lastPointerInScrollViewer = e.GetPosition(_scrollViewer);

            var hit = HitTestPositionInHost(posInHost);
            if (!hit.HasValue)
            {
                ClearSelection();
                return;
            }

            if (e.ClickCount >= 3)
            {
                var blockIdx = hit.Value.BlockIndex;
                var len = GetBlockTextLength(_blocks[blockIdx]);
                _anchor = (blockIdx, 0);
                _active = (blockIdx, len);
                ApplySelectionRange(_anchor.Value, _active.Value);
                e.Handled = true;
                return;
            }

            if (e.ClickCount == 2)
            {
                var (start, end) = FindWordBounds(_blocks[hit.Value.BlockIndex], hit.Value.CharIndex);
                _anchor = (hit.Value.BlockIndex, start);
                _active = (hit.Value.BlockIndex, end);
                ApplySelectionRange(_anchor.Value, _active.Value);
                e.Handled = true;
                return;
            }

            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && _anchor.HasValue)
            {
                _active = hit.Value;
                ApplySelectionRange(_anchor.Value, _active.Value);
                e.Handled = true;
                return;
            }

            _anchor = hit.Value;
            _active = hit.Value;
            ApplySelectionRange(_anchor.Value, _active.Value);
            _isDragging = true;
            e.Pointer.Capture(_host);
            e.Handled = true;
        }

        private void OnHostPointerMovedTunnel(object? sender, PointerEventArgs e)
        {
            if (!_isDragging || !_anchor.HasValue)
                return;

            _lastPointerInScrollViewer = e.GetPosition(_scrollViewer);
            var posInHost = e.GetPosition(_host);
            var hit = HitTestPositionInHost(posInHost);
            if (hit.HasValue)
            {
                _active = hit.Value;
                ApplySelectionRange(_anchor.Value, _active.Value);
            }

            UpdateAutoScrollState();
            e.Handled = true;
        }

        private void OnHostPointerReleasedTunnel(object? sender, PointerReleasedEventArgs e)
        {
            if (!_isDragging)
                return;

            StopDrag(releaseCapture: true, pointer: e.Pointer);
            e.Handled = true;
        }

        private void OnHostPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
        {
            StopDrag(releaseCapture: false);
        }

        private void StopDrag(bool releaseCapture, IPointer? pointer = null)
        {
            _isDragging = false;
            _autoScrollTimer.Stop();

            if (releaseCapture && pointer != null && ReferenceEquals(pointer.Captured, _host))
                pointer.Capture(null);
        }

        private void UpdateAutoScrollState()
        {
            var viewportHeight = _scrollViewer.Bounds.Height;
            var needScroll = viewportHeight > AutoScrollEdgeMargin * 2
                && (_lastPointerInScrollViewer.Y < AutoScrollEdgeMargin
                    || _lastPointerInScrollViewer.Y > viewportHeight - AutoScrollEdgeMargin);

            if (needScroll && !_autoScrollTimer.IsEnabled)
                _autoScrollTimer.Start();
            else if (!needScroll && _autoScrollTimer.IsEnabled)
                _autoScrollTimer.Stop();
        }

        private void AutoScrollTimer_OnTick(object? sender, EventArgs e)
        {
            if (!_isDragging || !_anchor.HasValue)
            {
                _autoScrollTimer.Stop();
                return;
            }

            var viewportHeight = _scrollViewer.Bounds.Height;
            double delta = 0;
            if (_lastPointerInScrollViewer.Y < AutoScrollEdgeMargin)
                delta = -AutoScrollStep;
            else if (_lastPointerInScrollViewer.Y > viewportHeight - AutoScrollEdgeMargin)
                delta = AutoScrollStep;

            if (Math.Abs(delta) < 0.1)
            {
                _autoScrollTimer.Stop();
                return;
            }

            var currentOffset = _scrollViewer.Offset.Y;
            var maxOffset = Math.Max(0, _scrollViewer.Extent.Height - _scrollViewer.Viewport.Height);
            var nextOffset = Math.Clamp(currentOffset + delta, 0, maxOffset);
            if (Math.Abs(nextOffset - currentOffset) < 0.5)
            {
                _autoScrollTimer.Stop();
                return;
            }

            _scrollViewer.Offset = new Vector(_scrollViewer.Offset.X, nextOffset);

            var translated = _scrollViewer.TranslatePoint(_lastPointerInScrollViewer, _host);
            if (translated.HasValue)
            {
                var hit = HitTestPositionInHost(translated.Value);
                if (hit.HasValue)
                {
                    _active = hit.Value;
                    ApplySelectionRange(_anchor.Value, _active.Value);
                }
            }
        }

        /// <summary>
        /// 2D 坐标命中测试：优先匹配同一水平行内距离光标最近的文本块（适配 4 列大区卡片），
        /// 若光标落在行间空隙则退化为距离最近的文本块，确保拖拽框选平滑不跳列。
        /// </summary>
        private (int BlockIndex, int CharIndex)? HitTestPositionInHost(Point posInHost)
        {
            if (_blocks.Count == 0)
                return null;

            var bestRowIndex = -1;
            var bestRowDx = double.PositiveInfinity;
            Rect bestRowRect = default;

            var bestFallbackIndex = -1;
            var bestFallbackScore = double.PositiveInfinity;
            Rect bestFallbackRect = default;

            for (var i = 0; i < _blocks.Count; i++)
            {
                var tb = _blocks[i];
                if (!tb.IsEffectivelyVisible || tb.Bounds.Width <= 0 || tb.Bounds.Height <= 0)
                    continue;

                var topLeft = tb.TranslatePoint(new Point(0, 0), _host);
                if (!topLeft.HasValue)
                    continue;

                var rect = new Rect(topLeft.Value, tb.Bounds.Size);
                var dx = HorizontalDistanceToRect(posInHost.X, rect);
                var dy = VerticalDistanceToRect(posInHost.Y, rect);

                // 同行命中（带 4px 纵向容差以覆盖紧凑行内边距）
                if (dy <= 4.0 && dx < bestRowDx)
                {
                    bestRowDx = dx;
                    bestRowIndex = i;
                    bestRowRect = rect;
                }

                // 兜底 2D 最近块：纵向偏差权重高于横向，避免垂直拖出卡片时误跳到邻列顶部
                var score = dx + dy * 1.4;
                if (score < bestFallbackScore)
                {
                    bestFallbackScore = score;
                    bestFallbackIndex = i;
                    bestFallbackRect = rect;
                }
            }

            if (bestRowIndex >= 0)
            {
                var local = new Point(posInHost.X - bestRowRect.Left, posInHost.Y - bestRowRect.Top);
                return (bestRowIndex, HitTestBlockPoint(_blocks[bestRowIndex], local));
            }

            if (bestFallbackIndex >= 0)
            {
                var local = new Point(posInHost.X - bestFallbackRect.Left, posInHost.Y - bestFallbackRect.Top);
                var charIndex = posInHost.Y > bestFallbackRect.Bottom
                    ? GetBlockTextLength(_blocks[bestFallbackIndex])
                    : posInHost.Y < bestFallbackRect.Top
                        ? 0
                        : HitTestBlockPoint(_blocks[bestFallbackIndex], local);
                return (bestFallbackIndex, charIndex);
            }

            return null;
        }

        private static double HorizontalDistanceToRect(double x, Rect rect)
        {
            if (x < rect.Left)
                return rect.Left - x;
            if (x > rect.Right)
                return x - rect.Right;
            return 0.0;
        }

        private static double VerticalDistanceToRect(double y, Rect rect)
        {
            if (y < rect.Top)
                return rect.Top - y;
            if (y > rect.Bottom)
                return y - rect.Bottom;
            return 0.0;
        }

        private static int HitTestBlockPoint(SelectableTextBlock tb, Point localPoint)
        {
            var maxLen = GetBlockTextLength(tb);
            if (maxLen == 0)
                return 0;

            var padding = tb.Padding;
            var adjustedPoint = new Point(
                Math.Max(0, localPoint.X - padding.Left),
                Math.Max(0, localPoint.Y - padding.Top));

            var hit = tb.TextLayout.HitTestPoint(adjustedPoint);
            var index = hit.TextPosition;
            if (hit.IsTrailing)
                index++;

            return Math.Clamp(index, 0, maxLen);
        }

        private void ApplySelectionRange(
            (int BlockIndex, int CharIndex) anchor,
            (int BlockIndex, int CharIndex) active)
        {
            if (_blocks.Count == 0)
                return;

            var start = anchor;
            var end = active;
            if (ComparePositions(start, end) > 0)
                (start, end) = (end, start);

            for (var i = 0; i < _blocks.Count; i++)
            {
                var tb = _blocks[i];
                var len = GetBlockTextLength(tb);

                if (i < start.BlockIndex || i > end.BlockIndex)
                {
                    if (tb.SelectionStart != 0 || tb.SelectionEnd != 0)
                        tb.ClearSelection();
                    continue;
                }

                var blockStart = i == start.BlockIndex ? Math.Clamp(start.CharIndex, 0, len) : 0;
                var blockEnd = i == end.BlockIndex ? Math.Clamp(end.CharIndex, 0, len) : len;

                if (blockStart == blockEnd)
                {
                    if (tb.SelectionStart != 0 || tb.SelectionEnd != 0)
                        tb.ClearSelection();
                }
                else
                {
                    tb.SelectionStart = blockStart;
                    tb.SelectionEnd = blockEnd;
                }
            }
        }

        private static int ComparePositions(
            (int BlockIndex, int CharIndex) left,
            (int BlockIndex, int CharIndex) right)
        {
            var cmp = left.BlockIndex.CompareTo(right.BlockIndex);
            return cmp != 0 ? cmp : left.CharIndex.CompareTo(right.CharIndex);
        }

        private static int GetBlockTextLength(SelectableTextBlock tb) => tb.Text?.Length ?? 0;

        private static string ExtractBlockSelectedText(SelectableTextBlock tb)
        {
            var text = tb.Text;
            if (string.IsNullOrEmpty(text))
                return string.Empty;

            var start = Math.Clamp(Math.Min(tb.SelectionStart, tb.SelectionEnd), 0, text.Length);
            var end = Math.Clamp(Math.Max(tb.SelectionStart, tb.SelectionEnd), 0, text.Length);
            return end > start ? text.Substring(start, end - start) : string.Empty;
        }

        private static (int Start, int End) FindWordBounds(SelectableTextBlock tb, int charIndex)
        {
            var text = tb.Text ?? string.Empty;
            if (text.Length == 0)
                return (0, 0);

            var idx = Math.Clamp(charIndex, 0, text.Length - 1);
            if (char.IsWhiteSpace(text[idx]))
                return (idx, Math.Min(idx + 1, text.Length));

            var isAsciiWord = IsAsciiWordChar(text[idx]);
            var start = idx;
            var end = idx + 1;

            if (isAsciiWord)
            {
                while (start > 0 && IsAsciiWordChar(text[start - 1]))
                    start--;
                while (end < text.Length && IsAsciiWordChar(text[end]))
                    end++;
            }
            else
            {
                while (start > 0 && !char.IsWhiteSpace(text[start - 1]) && !char.IsPunctuation(text[start - 1]))
                    start--;
                while (end < text.Length && !char.IsWhiteSpace(text[end]) && !char.IsPunctuation(text[end]))
                    end++;
            }

            return (start, end);
        }

        private static bool IsAsciiWordChar(char c) =>
            (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-';

        private static bool IsButtonOrScrollBar(Visual? visual)
        {
            var current = visual;
            while (current != null)
            {
                if (current is Button or ScrollBar or Thumb)
                    return true;
                current = current.GetVisualParent();
            }

            return false;
        }

        public void Dispose()
        {
            StopDrag(releaseCapture: false);
            _host.RemoveHandler(InputElement.PointerPressedEvent, OnHostPointerPressedTunnel);
            _host.RemoveHandler(InputElement.PointerMovedEvent, OnHostPointerMovedTunnel);
            _host.RemoveHandler(InputElement.PointerReleasedEvent, OnHostPointerReleasedTunnel);
            _host.RemoveHandler(InputElement.PointerCaptureLostEvent, OnHostPointerCaptureLost);
            _blocks.Clear();
        }
    }
}
