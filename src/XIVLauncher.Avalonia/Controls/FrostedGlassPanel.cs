#nullable enable

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace XIVLauncher.Avalonia.Controls
{
    /// <summary>
    /// 现代主题专用高性能物理磨砂玻璃容器：
    /// 1. 移除了 TopLevel.LayoutUpdated 与 BackdropHost.LayoutUpdated 的全窗口布局风暴监听，
    ///    改为仅响应宿主 SizeChanged、自身 ArrangeOverride 与 EffectiveViewportChanged；
    /// 2. 几何脏检查阶段预计算并缓存相对宿主偏移，Render() 阶段零视觉树遍历、零 GetTopLevel 调用；
    /// 3. 按卡片视口反推模糊底图精确源矩形 DrawImage(sourceSubRect, localRect)，减少超界像素光栅化；
    /// 4. 合并 Visual.Clip 与 DrawingContext 裁切避免双重圆角裁切，且在 TopHighlightOpacity == 1 时跳过冗余 PushOpacity 离屏合成层。
    /// </summary>
    public sealed class FrostedGlassPanel : Decorator
    {
        public static readonly StyledProperty<Bitmap?> BackdropImageProperty =
            AvaloniaProperty.Register<FrostedGlassPanel, Bitmap?>(nameof(BackdropImage));

        public static readonly StyledProperty<Visual?> BackdropHostProperty =
            AvaloniaProperty.Register<FrostedGlassPanel, Visual?>(nameof(BackdropHost));

        public static readonly StyledProperty<bool> IsDarkThemeProperty =
            AvaloniaProperty.Register<FrostedGlassPanel, bool>(nameof(IsDarkTheme), defaultValue: true);

        public static readonly StyledProperty<CornerRadius> CornerRadiusProperty =
            AvaloniaProperty.Register<FrostedGlassPanel, CornerRadius>(nameof(CornerRadius), new CornerRadius(8));

        public static readonly StyledProperty<IBrush?> TintBrushProperty =
            AvaloniaProperty.Register<FrostedGlassPanel, IBrush?>(nameof(TintBrush));

        public static readonly StyledProperty<IBrush?> BorderBrushProperty =
            AvaloniaProperty.Register<FrostedGlassPanel, IBrush?>(nameof(BorderBrush));

        public static readonly StyledProperty<double> BorderWidthProperty =
            AvaloniaProperty.Register<FrostedGlassPanel, double>(nameof(BorderWidth), defaultValue: 1.0);

        public static readonly StyledProperty<double> TopHighlightOpacityProperty =
            AvaloniaProperty.Register<FrostedGlassPanel, double>(nameof(TopHighlightOpacity), defaultValue: 1.0);

        public static readonly StyledProperty<bool> ApplyAtmosphereOverlayProperty =
            AvaloniaProperty.Register<FrostedGlassPanel, bool>(nameof(ApplyAtmosphereOverlay), defaultValue: true);

        private Visual? _subscribedHost;
        private TopLevel? _cachedPanelRoot;
        private TopLevel? _cachedHostRoot;
        private WindowBase? _subscribedPopupWindow;

        // 几何脏检查与 Render 复用缓存：避免 Render() 内部重复遍历视觉树
        private Size _lastLocalSize;
        private Size _lastHostSize;
        private Point _lastLayoutOffsetInHost = new(double.NaN, double.NaN);
        private bool _hasValidGeometry;

        // 圆角裁切与描边画笔缓存
        private Size _lastClipSize;
        private CornerRadius _lastClipRadius;
        private bool _hasRoundedVisualClip;
        private Pen? _cachedOuterPen;
        private IBrush? _cachedOuterPenBrush;
        private double _cachedOuterPenWidth;

        internal int GeometryInvalidationCount { get; private set; }

        static FrostedGlassPanel()
        {
            AffectsRender<FrostedGlassPanel>(
                BackdropImageProperty,
                BackdropHostProperty,
                IsDarkThemeProperty,
                CornerRadiusProperty,
                TintBrushProperty,
                BorderBrushProperty,
                BorderWidthProperty,
                TopHighlightOpacityProperty,
                ApplyAtmosphereOverlayProperty);
        }

        public FrostedGlassPanel()
        {
            ClipToBounds = true;
            EffectiveViewportChanged += OnEffectiveViewportChanged;
        }

        public Bitmap? BackdropImage
        {
            get => GetValue(BackdropImageProperty);
            set => SetValue(BackdropImageProperty, value);
        }

        public Visual? BackdropHost
        {
            get => GetValue(BackdropHostProperty);
            set => SetValue(BackdropHostProperty, value);
        }

        public bool IsDarkTheme
        {
            get => GetValue(IsDarkThemeProperty);
            set => SetValue(IsDarkThemeProperty, value);
        }

        public CornerRadius CornerRadius
        {
            get => GetValue(CornerRadiusProperty);
            set => SetValue(CornerRadiusProperty, value);
        }

        public IBrush? TintBrush
        {
            get => GetValue(TintBrushProperty);
            set => SetValue(TintBrushProperty, value);
        }

        public IBrush? BorderBrush
        {
            get => GetValue(BorderBrushProperty);
            set => SetValue(BorderBrushProperty, value);
        }

        public double BorderWidth
        {
            get => GetValue(BorderWidthProperty);
            set => SetValue(BorderWidthProperty, value);
        }

        public double TopHighlightOpacity
        {
            get => GetValue(TopHighlightOpacityProperty);
            set => SetValue(TopHighlightOpacityProperty, value);
        }

        public bool ApplyAtmosphereOverlay
        {
            get => GetValue(ApplyAtmosphereOverlayProperty);
            set => SetValue(ApplyAtmosphereOverlayProperty, value);
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == BackdropHostProperty)
            {
                ResubscribeHost(change.NewValue as Visual);
                ResetGeometryCache();
            }
            else if (change.Property == CornerRadiusProperty)
            {
                UpdateRoundedClip(Bounds.Size);
            }
            else if (change.Property == IsVisibleProperty && change.GetNewValue<bool>())
            {
                ResetGeometryCache();
                InvalidateIfGeometryChanged();
            }
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var arranged = base.ArrangeOverride(finalSize);
            UpdateRoundedClip(arranged);
            InvalidateIfGeometryChanged(arranged);
            return arranged;
        }

        private void UpdateRoundedClip(Size size)
        {
            if (size == _lastClipSize && CornerRadius == _lastClipRadius)
                return;

            _lastClipSize = size;
            _lastClipRadius = CornerRadius;

            var radius = Math.Max(
                Math.Max(CornerRadius.TopLeft, CornerRadius.TopRight),
                Math.Max(CornerRadius.BottomLeft, CornerRadius.BottomRight));

            if (size.Width <= 0 || size.Height <= 0 || radius <= 0)
            {
                Clip = null;
                _hasRoundedVisualClip = false;
                return;
            }

            // Visual.Clip 同时裁切本面板绘制与子控件内容，因此 Render() 中无需再做第二次重复圆角 PushClip
            Clip = new RectangleGeometry
            {
                Rect = new Rect(size),
                RadiusX = radius,
                RadiusY = radius,
            };
            _hasRoundedVisualClip = true;
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            _cachedPanelRoot = TopLevel.GetTopLevel(this);
            _cachedHostRoot = _subscribedHost != null ? TopLevel.GetTopLevel(_subscribedHost) : null;
            UpdatePopupWindowSubscription();
            ResetGeometryCache();

            // Popup/Flyout（含 OverlayLayer 弹层）首帧可能在布局后才落到最终坐标，渲染阶段补一次对齐检查
            if (_cachedPanelRoot != null && _cachedHostRoot != null)
            {
                Dispatcher.UIThread.Post(() => InvalidateIfGeometryChanged(), DispatcherPriority.Render);
            }
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            UnsubscribePopupWindow();
            ResubscribeHost(null);
            _cachedPanelRoot = null;
            _cachedHostRoot = null;
            ResetGeometryCache();
        }

        private void ResubscribeHost(Visual? newHost)
        {
            if (_subscribedHost is Control oldControl)
                oldControl.SizeChanged -= OnHostSizeChanged;

            _subscribedHost = newHost;
            _cachedHostRoot = newHost != null ? TopLevel.GetTopLevel(newHost) : null;

            if (_subscribedHost is Control newControl)
                newControl.SizeChanged += OnHostSizeChanged;

            if (_cachedPanelRoot != null)
                UpdatePopupWindowSubscription();
        }

        private void UpdatePopupWindowSubscription()
        {
            var nextPopupWindow = _cachedPanelRoot is WindowBase window
                && _cachedHostRoot != null
                && !ReferenceEquals(_cachedPanelRoot, _cachedHostRoot)
                ? window
                : null;

            if (ReferenceEquals(_subscribedPopupWindow, nextPopupWindow))
                return;

            UnsubscribePopupWindow();
            _subscribedPopupWindow = nextPopupWindow;
            if (_subscribedPopupWindow != null)
                _subscribedPopupWindow.PositionChanged += OnPopupPositionChanged;
        }

        private void UnsubscribePopupWindow()
        {
            if (_subscribedPopupWindow != null)
            {
                _subscribedPopupWindow.PositionChanged -= OnPopupPositionChanged;
                _subscribedPopupWindow = null;
            }
        }

        private void OnPopupPositionChanged(object? sender, PixelPointEventArgs e)
        {
            InvalidateIfGeometryChanged();
        }

        private void ResetGeometryCache()
        {
            _lastLocalSize = default;
            _lastHostSize = default;
            _lastLayoutOffsetInHost = new Point(double.NaN, double.NaN);
            _hasValidGeometry = false;
        }

        private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
        {
            InvalidateIfGeometryChanged();
        }

        private void OnHostSizeChanged(object? sender, SizeChangedEventArgs e)
        {
            InvalidateIfGeometryChanged();
        }

        /// <summary>
        /// 仅在自身尺寸、背景宿主尺寸或相对宿主的布局位置发生变化时触发视觉重绘。
        /// </summary>
        public bool InvalidateIfGeometryChanged() => InvalidateIfGeometryChanged(Bounds.Size);

        private bool InvalidateIfGeometryChanged(Size localSize)
        {
            if (!IsVisible)
                return false;

            if (localSize.Width <= 0 || localSize.Height <= 0)
                return false;

            var host = BackdropHost;
            var hostSize = host?.Bounds.Size ?? localSize;
            var offset = ComputeLayoutOffsetInHost(host);

            if (_hasValidGeometry
                && NearlyEqual(localSize.Width, _lastLocalSize.Width)
                && NearlyEqual(localSize.Height, _lastLocalSize.Height)
                && NearlyEqual(hostSize.Width, _lastHostSize.Width)
                && NearlyEqual(hostSize.Height, _lastHostSize.Height)
                && NearlyEqual(offset.X, _lastLayoutOffsetInHost.X)
                && NearlyEqual(offset.Y, _lastLayoutOffsetInHost.Y))
            {
                return false;
            }

            _lastLocalSize = localSize;
            _lastHostSize = hostSize;
            _lastLayoutOffsetInHost = offset;
            _hasValidGeometry = true;
            GeometryInvalidationCount++;
            InvalidateVisual();
            return true;
        }

        private Point ComputeLayoutOffsetInHost(Visual? host)
        {
            if (host == null)
                return default;

            // Popup/Flyout 渲染在独立 TopLevel 中，与主窗口视觉树不相连；用屏幕坐标还原面板相对背景宿主的偏移。
            var panelRoot = _cachedPanelRoot ?? (_cachedPanelRoot = TopLevel.GetTopLevel(this));
            var hostRoot = _cachedHostRoot ?? (_cachedHostRoot = TopLevel.GetTopLevel(host));
            if (panelRoot != null && hostRoot != null && !ReferenceEquals(panelRoot, hostRoot))
            {
                // 屏幕坐标使用“桌面缩放”（macOS 恒为 1、Windows 为 DPI 缩放），不能使用渲染倍率 RenderScaling
                var scaling = hostRoot is WindowBase hostWindow && hostWindow.DesktopScaling > 0
                    ? hostWindow.DesktopScaling
                    : hostRoot.RenderScaling;
                if (scaling <= 0)
                    scaling = 1.0;

                var panelOrigin = panelRoot.PointToScreen(default);
                var hostOrigin = host.PointToScreen(default);
                var offsetInPanelRoot = ComputeLayoutOffsetToRoot(this, panelRoot);
                return new Point(
                    (panelOrigin.X - hostOrigin.X) / scaling + offsetInPanelRoot.X,
                    (panelOrigin.Y - hostOrigin.Y) / scaling + offsetInPanelRoot.Y);
            }

            // 沿视觉树向上累加静态布局 Bounds.Position，忽略父容器临时 RenderTransform（如缩放/淡入动效）
            var hostParent = host.GetVisualParent();
            double x = 0;
            double y = 0;
            Visual? current = this;
            while (current != null)
            {
                if (ReferenceEquals(current, host))
                    return new Point(x, y);

                if (hostParent != null && ReferenceEquals(current, hostParent))
                    return new Point(x - host.Bounds.X, y - host.Bounds.Y);

                x += current.Bounds.X;
                y += current.Bounds.Y;
                current = current.GetVisualParent();
            }

            // 处于同一 TopLevel 的兄弟分支（例如 OverlayLayer 中的 Popup 与主内容区 BackdropHost）时，
            // 分别计算双方到 TopLevel 根的静态布局偏移再相减，避免首帧入场 RenderTransform 造成背景错位。
            if (panelRoot != null && ReferenceEquals(panelRoot, hostRoot))
            {
                var panelInRoot = ComputeLayoutOffsetToRoot(this, panelRoot);
                var hostInRoot = ComputeLayoutOffsetToRoot(host, hostRoot);
                return new Point(panelInRoot.X - hostInRoot.X, panelInRoot.Y - hostInRoot.Y);
            }

            if (this.TransformToVisual(host) is { } matrix)
                return matrix.Transform(default);

            return default;
        }

        private static Point ComputeLayoutOffsetToRoot(Visual visual, Visual root)
        {
            double x = 0;
            double y = 0;
            Visual? current = visual;
            while (current != null && !ReferenceEquals(current, root))
            {
                x += current.Bounds.X;
                y += current.Bounds.Y;
                current = current.GetVisualParent();
            }

            return new Point(x, y);
        }

        private static bool NearlyEqual(double a, double b) =>
            !double.IsNaN(a) && !double.IsNaN(b) && Math.Abs(a - b) < 0.25;

        public override void Render(DrawingContext context)
        {
            var rect = new Rect(Bounds.Size);
            if (rect.Width <= 0 || rect.Height <= 0)
                return;

            // 仅在首次未计算缓存时兜底算一次；常规重绘直接复用缓存坐标，零视觉树遍历
            if (!_hasValidGeometry)
            {
                var host = BackdropHost;
                _lastLocalSize = rect.Size;
                _lastHostSize = host?.Bounds.Size ?? rect.Size;
                _lastLayoutOffsetInHost = ComputeLayoutOffsetInHost(host);
                _hasValidGeometry = true;
            }

            if (_hasRoundedVisualClip)
            {
                DrawAlignedBlurredBackdrop(context, rect);
                DrawGlassTintAndRefraction(context, rect);
            }
            else
            {
                var roundedRect = new RoundedRect(rect, CornerRadius);
                using (context.PushClip(roundedRect))
                {
                    DrawAlignedBlurredBackdrop(context, rect);
                    DrawGlassTintAndRefraction(context, rect);
                }
            }

            DrawGlassBorders(context, rect);
        }

        private void DrawAlignedBlurredBackdrop(DrawingContext context, Rect localRect)
        {
            var bitmap = BackdropImage;
            if (bitmap == null)
                return;

            var hostSize = _lastHostSize;
            if (hostSize.Width <= 0 || hostSize.Height <= 0)
                return;

            var topLeftInHost = _lastLayoutOffsetInHost;
            var bmpW = bitmap.Size.Width;
            var bmpH = bitmap.Size.Height;
            if (bmpW <= 0 || bmpH <= 0)
                return;

            // 复刻 Image Stretch="UniformToFill" 在宿主画布上的实际绘制矩阵，并反推出卡片区域对应的精确源矩形
            var scale = Math.Max(hostSize.Width / bmpW, hostSize.Height / bmpH);
            var scaledW = bmpW * scale;
            var scaledH = bmpH * scale;
            var offsetX = (hostSize.Width - scaledW) * 0.5;
            var offsetY = (hostSize.Height - scaledH) * 0.5;

            var invScale = 1.0 / scale;
            var srcX = (topLeftInHost.X - offsetX) * invScale;
            var srcY = (topLeftInHost.Y - offsetY) * invScale;
            var srcW = localRect.Width * invScale;
            var srcH = localRect.Height * invScale;

            // 若卡片全部落在源图范围内，使用精确子矩形采样避免提交全屏超界图像
            if (srcX >= 0 && srcY >= 0 && srcX + srcW <= bmpW && srcY + srcH <= bmpH)
            {
                context.DrawImage(bitmap, new Rect(srcX, srcY, srcW, srcH), localRect);
            }
            else
            {
                var destInLocal = new Rect(
                    offsetX - topLeftInHost.X,
                    offsetY - topLeftInHost.Y,
                    scaledW,
                    scaledH);
                context.DrawImage(bitmap, new Rect(0, 0, bmpW, bmpH), destInLocal);
            }

            // 同步绘制与底层一致的氛围渐变，保证玻璃下方明暗过渡与外部壁纸完全连续
            if (ApplyAtmosphereOverlay)
            {
                var hostRectInLocal = new Rect(-topLeftInHost.X, -topLeftInHost.Y, hostSize.Width, hostSize.Height);
                var atmosphereBrush = IsDarkTheme ? DarkAtmosphereBrush : LightAtmosphereBrush;
                context.FillRectangle(atmosphereBrush, hostRectInLocal);
            }
        }

        private void DrawGlassTintAndRefraction(DrawingContext context, Rect rect)
        {
            var tint = TintBrush ?? (IsDarkTheme ? DefaultDarkTintBrush : DefaultLightTintBrush);
            context.FillRectangle(tint, rect);

            var highlightOpacity = TopHighlightOpacity;
            if (highlightOpacity <= 0.001)
                return;

            var sheenBrush = IsDarkTheme ? DarkSheenBrush : LightSheenBrush;
            if (highlightOpacity >= 0.999)
            {
                context.FillRectangle(sheenBrush, rect);
            }
            else
            {
                using (context.PushOpacity(highlightOpacity))
                {
                    context.FillRectangle(sheenBrush, rect);
                }
            }
        }

        private void DrawGlassBorders(DrawingContext context, Rect rect)
        {
            var bw = BorderWidth;
            if (bw > 0)
            {
                var outerBrush = BorderBrush ?? (IsDarkTheme ? DefaultDarkBorderBrush : DefaultLightBorderBrush);
                if (!ReferenceEquals(outerBrush, Brushes.Transparent))
                {
                    if (_cachedOuterPen == null
                        || !ReferenceEquals(_cachedOuterPenBrush, outerBrush)
                        || Math.Abs(_cachedOuterPenWidth - bw) > 0.001)
                    {
                        _cachedOuterPen = new Pen(outerBrush, bw);
                        _cachedOuterPenBrush = outerBrush;
                        _cachedOuterPenWidth = bw;
                    }

                    var half = bw * 0.5;
                    var outerRect = rect.Deflate(half);
                    context.DrawRectangle(
                        null,
                        _cachedOuterPen,
                        new RoundedRect(outerRect, CornerRadius));
                }
            }

            // 顶部 1px 玻璃边缘折射高光线（TopHighlightOpacity == 1 时直接绘制，零离屏 SaveLayer）
            var highlightOpacity = TopHighlightOpacity;
            if (highlightOpacity > 0.001 && rect.Width > 8)
            {
                var innerTopPen = IsDarkTheme ? DarkInnerEdgePen : LightInnerEdgePen;
                var highlightRect = rect.Deflate(bw > 0 ? bw * 0.5 : 0.5);
                if (highlightRect.Width > 0 && highlightRect.Height > 0)
                {
                    var roundedHighlight = new RoundedRect(highlightRect, CornerRadius);
                    if (highlightOpacity >= 0.999)
                    {
                        context.DrawRectangle(null, innerTopPen, roundedHighlight);
                    }
                    else
                    {
                        using (context.PushOpacity(highlightOpacity))
                        {
                            context.DrawRectangle(null, innerTopPen, roundedHighlight);
                        }
                    }
                }
            }
        }

        private static readonly IBrush DefaultDarkTintBrush = new SolidColorBrush(Color.FromArgb(168, 10, 10, 14));
        private static readonly IBrush DefaultLightTintBrush = new SolidColorBrush(Color.FromArgb(192, 245, 246, 250));

        private static readonly IBrush DefaultDarkBorderBrush = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255));
        private static readonly IBrush DefaultLightBorderBrush = new SolidColorBrush(Color.FromArgb(38, 0, 0, 0));

        private static readonly IBrush DarkSheenBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0.25, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(26, 255, 255, 255), 0.0),
                new GradientStop(Color.FromArgb(8, 255, 255, 255), 0.32),
                new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.72),
            }
        };

        private static readonly IBrush LightSheenBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0.25, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(115, 255, 255, 255), 0.0),
                new GradientStop(Color.FromArgb(35, 255, 255, 255), 0.35),
                new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.75),
            }
        };

        private static readonly IBrush DarkInnerEdgeBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(30, 255, 255, 255), 0.0),
                new GradientStop(Color.FromArgb(8, 255, 255, 255), 0.35),
                new GradientStop(Color.FromArgb(3, 255, 255, 255), 1.0),
            }
        };

        private static readonly IBrush LightInnerEdgeBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(112, 255, 255, 255), 0.0),
                new GradientStop(Color.FromArgb(32, 255, 255, 255), 0.4),
                new GradientStop(Color.FromArgb(10, 255, 255, 255), 1.0),
            }
        };

        private static readonly Pen DarkInnerEdgePen = new(DarkInnerEdgeBrush, 1);
        private static readonly Pen LightInnerEdgePen = new(LightInnerEdgeBrush, 1);

        private static readonly IBrush DarkAtmosphereBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(148, 12, 12, 16), 0.00),
                new GradientStop(Color.FromArgb(72, 12, 12, 16), 0.14),
                new GradientStop(Color.FromArgb(18, 12, 12, 16), 0.26),
                new GradientStop(Color.FromArgb(0, 12, 12, 16), 0.36),
                new GradientStop(Color.FromArgb(0, 12, 12, 16), 0.64),
                new GradientStop(Color.FromArgb(68, 12, 12, 16), 0.84),
                new GradientStop(Color.FromArgb(165, 12, 12, 16), 1.00),
            }
        };

        private static readonly IBrush LightAtmosphereBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(156, 255, 255, 255), 0.00),
                new GradientStop(Color.FromArgb(80, 255, 255, 255), 0.14),
                new GradientStop(Color.FromArgb(24, 255, 255, 255), 0.26),
                new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.36),
                new GradientStop(Color.FromArgb(0, 255, 255, 255), 1.00),
            }
        };
    }
}
