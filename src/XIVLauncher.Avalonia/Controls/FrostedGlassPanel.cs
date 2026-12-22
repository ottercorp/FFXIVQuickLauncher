#nullable enable

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace XIVLauncher.Avalonia.Controls
{
    /// <summary>
    /// 现代主题专用物理磨砂玻璃容器。
    /// 将全屏模糊壁纸按与主背景完全一致的 UniformToFill 几何矩阵实时对齐裁剪绘制到当前卡片区域，
    /// 并叠加半透明玻璃着色层、顶部物理折射高光与内外双边框，在 Avalonia 中复刻 Chromium 的 backdrop-filter 毛玻璃质感。
    /// 已针对长内容滚动、窗口实时缩放及 GPU 合成动效做脏区判定与笔刷/裁切缓存优化，静止或纯滚动时零多余重绘。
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
        private TopLevel? _subscribedRoot;

        // 几何脏检查缓存：仅当宿主尺寸、自身尺寸或相对宿主的布局坐标实际变化时才触发重绘，
        // 避免滚动长列表或按钮悬停引发的 LayoutUpdated 触发无意义全卡重绘。
        private Size _lastLocalSize;
        private Size _lastHostSize;
        private Point _lastLayoutOffsetInHost = new(double.NaN, double.NaN);

        // 圆角裁切与描边画笔缓存：窗口缩放拖拽期间减少对象分配
        private Size _lastClipSize;
        private CornerRadius _lastClipRadius;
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
            LayoutUpdated += OnPanelLayoutUpdated;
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
            }
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var arranged = base.ArrangeOverride(finalSize);
            UpdateRoundedClip(arranged);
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
                return;
            }

            // 对齐圆角裁剪区域，防止内部子面板（如设置侧栏）的直角背景溢出遮盖玻璃圆角
            Clip = new RectangleGeometry
            {
                Rect = new Rect(size),
                RadiusX = radius,
                RadiusY = radius,
            };
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            SubscribeRoot();
            ResetGeometryCache();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            ResubscribeHost(null);
            SubscribeRoot(null);
            ResetGeometryCache();
        }

        private void SubscribeRoot(TopLevel? root = null)
        {
            root ??= TopLevel.GetTopLevel(this);
            if (ReferenceEquals(root, _subscribedRoot))
                return;

            if (_subscribedRoot != null)
                _subscribedRoot.LayoutUpdated -= OnPanelLayoutUpdated;

            _subscribedRoot = root;

            if (_subscribedRoot != null)
                _subscribedRoot.LayoutUpdated += OnPanelLayoutUpdated;
        }

        private void ResubscribeHost(Visual? newHost)
        {
            if (_subscribedHost is Layoutable oldLayoutable)
                oldLayoutable.LayoutUpdated -= OnPanelLayoutUpdated;

            _subscribedHost = newHost;

            if (_subscribedHost is Layoutable newLayoutable)
                newLayoutable.LayoutUpdated += OnPanelLayoutUpdated;
        }

        private void ResetGeometryCache()
        {
            _lastLocalSize = default;
            _lastHostSize = default;
            _lastLayoutOffsetInHost = new Point(double.NaN, double.NaN);
        }

        private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
        {
            InvalidateIfGeometryChanged();
        }

        private void OnPanelLayoutUpdated(object? sender, EventArgs e)
        {
            InvalidateIfGeometryChanged();
        }

        /// <summary>
        /// 仅在自身尺寸、背景宿主尺寸或相对宿主的布局位置发生变化时触发视觉重绘。
        /// </summary>
        public bool InvalidateIfGeometryChanged()
        {
            if (!IsVisible)
                return false;

            var localSize = Bounds.Size;
            if (localSize.Width <= 0 || localSize.Height <= 0)
                return false;

            var host = BackdropHost;
            var hostSize = host?.Bounds.Size ?? localSize;
            var offset = ComputeLayoutOffsetInHost(host);

            if (NearlyEqual(localSize.Width, _lastLocalSize.Width)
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
            GeometryInvalidationCount++;
            InvalidateVisual();
            return true;
        }

        private Point ComputeLayoutOffsetInHost(Visual? host)
        {
            if (host == null)
                return default;

            // Popup/Flyout 渲染在独立 TopLevel 中，与主窗口视觉树不相连；用屏幕坐标还原面板相对背景宿主的偏移。
            // 只累加到 PopupRoot 的静态布局 Bounds，忽略弹层内部展开动画的 RenderTransform，避免模糊底图跟动画抖动。
            var panelRoot = TopLevel.GetTopLevel(this);
            var hostRoot = TopLevel.GetTopLevel(host);
            if (panelRoot != null && hostRoot != null && !ReferenceEquals(panelRoot, hostRoot))
            {
                // 屏幕坐标使用“桌面缩放”（macOS 恒为 1、Windows 为 DPI 缩放），不能使用渲染倍率 RenderScaling，
                // 否则 Retina 屏幕上会把弹层相对主窗口的偏移缩小一半，导致采样到错误的壁纸区域。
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

            // 沿视觉树向上累加静态布局 Bounds.Position，忽略父容器临时 RenderTransform（如缩放/淡入动效），
            // 确保弹窗动画期间完全由 GPU 合成而不引发每帧重绘与纹理抖动，同时在窗口拖拽缩放时像素级精准对齐。
            // 注意 BackdropHost 可能是同级背景层，因此同时兼容“host 为祖先”和“host.Parent 为共同祖先”两种结构。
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

            var roundedRect = new RoundedRect(rect, CornerRadius);
            using (context.PushClip(roundedRect))
            {
                DrawAlignedBlurredBackdrop(context, rect);
                DrawGlassTintAndRefraction(context, rect);
            }

            // 外描边 + 顶部 1px 内折射高光边（复刻原版 1px 玻璃切面）
            DrawGlassBorders(context, rect);
        }

        private void DrawAlignedBlurredBackdrop(DrawingContext context, Rect localRect)
        {
            var bitmap = BackdropImage;
            if (bitmap == null)
                return;

            var host = BackdropHost;
            var hostSize = host?.Bounds.Size ?? localRect.Size;
            if (hostSize.Width <= 0 || hostSize.Height <= 0)
                return;

            var topLeftInHost = ComputeLayoutOffsetInHost(host);

            // 复刻 Image Stretch="UniformToFill" 在宿主画布上的实际绘制区域
            var bmpW = bitmap.Size.Width;
            var bmpH = bitmap.Size.Height;
            if (bmpW <= 0 || bmpH <= 0)
                return;

            var scale = Math.Max(hostSize.Width / bmpW, hostSize.Height / bmpH);
            var scaledW = bmpW * scale;
            var scaledH = bmpH * scale;
            var offsetX = (hostSize.Width - scaledW) * 0.5;
            var offsetY = (hostSize.Height - scaledH) * 0.5;

            var destInLocal = new Rect(
                offsetX - topLeftInHost.X,
                offsetY - topLeftInHost.Y,
                scaledW,
                scaledH);

            context.DrawImage(bitmap, new Rect(0, 0, bmpW, bmpH), destInLocal);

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

            if (TopHighlightOpacity <= 0)
                return;

            using (context.PushOpacity(TopHighlightOpacity))
            {
                var sheenBrush = IsDarkTheme ? DarkSheenBrush : LightSheenBrush;
                context.FillRectangle(sheenBrush, rect);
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

            // 顶部 1px 玻璃边缘折射高光线（与最外层描边重合，不再向内偏移）
            if (TopHighlightOpacity > 0 && rect.Width > 8)
            {
                var innerTopPen = IsDarkTheme ? DarkInnerEdgePen : LightInnerEdgePen;
                var highlightRect = rect.Deflate(bw > 0 ? bw * 0.5 : 0.5);
                if (highlightRect.Width > 0 && highlightRect.Height > 0)
                {
                    using (context.PushOpacity(TopHighlightOpacity))
                    {
                        context.DrawRectangle(
                            null,
                            innerTopPen,
                            new RoundedRect(highlightRect, CornerRadius));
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
