#nullable enable

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace XIVLauncher.Avalonia.Controls
{
    /// <summary>
    /// 现代主题专用物理磨砂玻璃容器。
    /// 将全屏模糊壁纸按与主背景完全一致的 UniformToFill 几何矩阵实时对齐裁剪绘制到当前卡片区域，
    /// 并叠加半透明玻璃着色层、顶部物理折射高光与内外双边框，在 Avalonia 中复刻 Chromium 的 backdrop-filter 毛玻璃质感。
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
            EffectiveViewportChanged += (_, _) => InvalidateVisual();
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
            }
            else if (change.Property == CornerRadiusProperty)
            {
                UpdateRoundedClip(Bounds.Size);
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

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            ResubscribeHost(null);
        }

        private void ResubscribeHost(Visual? newHost)
        {
            if (_subscribedHost is Layoutable oldLayoutable)
                oldLayoutable.LayoutUpdated -= OnPanelLayoutUpdated;

            _subscribedHost = newHost;

            if (_subscribedHost is Layoutable newLayoutable)
                newLayoutable.LayoutUpdated += OnPanelLayoutUpdated;
        }

        private void OnPanelLayoutUpdated(object? sender, EventArgs e)
        {
            if (IsVisible && Bounds.Width > 0 && Bounds.Height > 0)
                InvalidateVisual();
        }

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

            var topLeftInHost = new Point(0, 0);
            if (host != null && this.TransformToVisual(host) is { } matrix)
            {
                topLeftInHost = matrix.Transform(new Point(0, 0));
            }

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
                var half = bw * 0.5;
                var outerRect = rect.Deflate(half);
                context.DrawRectangle(
                    null,
                    new Pen(outerBrush, bw),
                    new RoundedRect(outerRect, CornerRadius));
            }

            // 顶部 1px 玻璃边缘折射高光线
            if (TopHighlightOpacity > 0 && rect.Width > 8)
            {
                var innerTopBrush = IsDarkTheme ? DarkInnerEdgeBrush : LightInnerEdgeBrush;
                var insetRect = rect.Deflate(1.5);
                if (insetRect.Width > 0 && insetRect.Height > 0)
                {
                    using (context.PushOpacity(TopHighlightOpacity))
                    {
                        context.DrawRectangle(
                            null,
                            new Pen(innerTopBrush, 1),
                            new RoundedRect(insetRect, ShrinkCornerRadius(CornerRadius, 1)));
                    }
                }
            }
        }

        private static CornerRadius ShrinkCornerRadius(CornerRadius r, double amount) => new(
            Math.Max(0, r.TopLeft - amount),
            Math.Max(0, r.TopRight - amount),
            Math.Max(0, r.BottomRight - amount),
            Math.Max(0, r.BottomLeft - amount));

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
                new GradientStop(Color.FromArgb(52, 255, 255, 255), 0.0),
                new GradientStop(Color.FromArgb(14, 255, 255, 255), 0.35),
                new GradientStop(Color.FromArgb(6, 255, 255, 255), 1.0),
            }
        };

        private static readonly IBrush LightInnerEdgeBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(190, 255, 255, 255), 0.0),
                new GradientStop(Color.FromArgb(60, 255, 255, 255), 0.4),
                new GradientStop(Color.FromArgb(18, 255, 255, 255), 1.0),
            }
        };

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
