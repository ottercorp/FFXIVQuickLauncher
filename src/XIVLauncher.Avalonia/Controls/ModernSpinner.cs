#nullable enable

using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using XIVLauncher.Avalonia.Motion;

namespace XIVLauncher.Avalonia.Controls
{
    /// <summary>
    /// 现代模式专用高帧率环形加载指示器。
    /// 仅在初始化/样式变化时构建静态底环与圆头弧段，运行期间完全由 VSync 帧回调驱动 GPU 合成的
    /// RotateTransform.Angle，彻底消除 Material.Avalonia 默认循环 ProgressBar 的逐帧几何重建、
    /// 分段速度跳变及可见性切换时的时间戳跳帧问题。
    /// </summary>
    public sealed class ModernSpinner : Panel
    {
        public static readonly StyledProperty<IBrush?> ForegroundProperty =
            AvaloniaProperty.Register<ModernSpinner, IBrush?>(nameof(Foreground), new SolidColorBrush(Color.Parse("#FF7C4BFF")));

        public static readonly StyledProperty<double> StrokeThicknessProperty =
            AvaloniaProperty.Register<ModernSpinner, double>(nameof(StrokeThickness), 3.0);

        public static readonly StyledProperty<double> TrackOpacityProperty =
            AvaloniaProperty.Register<ModernSpinner, double>(nameof(TrackOpacity), 0.18);

        public static readonly StyledProperty<bool> IsActiveProperty =
            AvaloniaProperty.Register<ModernSpinner, bool>(nameof(IsActive), true);

        public static readonly StyledProperty<double> DegreesPerSecondProperty =
            AvaloniaProperty.Register<ModernSpinner, double>(nameof(DegreesPerSecond), 340.0);

        // 单帧最大时间步长限制（50ms），避免短暂调度延迟导致角度突跳
        private const double MaxDeltaSeconds = 0.05;

        private readonly Ellipse _trackRing;
        private readonly Arc _indicatorArc;
        private readonly RotateTransform _rotateTransform;

        private bool _isAttached;
        private bool _frameRequested;
        private long _lastTimestamp;
        private TopLevel? _hookedTopLevel;

        public ModernSpinner()
        {
            IsHitTestVisible = false;

            _trackRing = new Ellipse
            {
                Fill = Brushes.Transparent,
                IsHitTestVisible = false,
            };

            _rotateTransform = new RotateTransform(0.0);
            _indicatorArc = new Arc
            {
                StartAngle = -90.0,
                SweepAngle = 108.0,
                Fill = Brushes.Transparent,
                StrokeLineCap = PenLineCap.Round,
                RenderTransformOrigin = RelativePoint.Center,
                RenderTransform = _rotateTransform,
                IsHitTestVisible = false,
            };

            Children.Add(_trackRing);
            Children.Add(_indicatorArc);

            SyncStrokeAppearance();
            EffectiveViewportChanged += OnEffectiveViewportChanged;
        }

        public IBrush? Foreground
        {
            get => GetValue(ForegroundProperty);
            set => SetValue(ForegroundProperty, value);
        }

        public double StrokeThickness
        {
            get => GetValue(StrokeThicknessProperty);
            set => SetValue(StrokeThicknessProperty, value);
        }

        public double TrackOpacity
        {
            get => GetValue(TrackOpacityProperty);
            set => SetValue(TrackOpacityProperty, value);
        }

        public bool IsActive
        {
            get => GetValue(IsActiveProperty);
            set => SetValue(IsActiveProperty, value);
        }

        public double DegreesPerSecond
        {
            get => GetValue(DegreesPerSecondProperty);
            set => SetValue(DegreesPerSecondProperty, value);
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);

            if (change.Property == ForegroundProperty
                || change.Property == StrokeThicknessProperty
                || change.Property == TrackOpacityProperty)
            {
                SyncStrokeAppearance();
            }
            else if (change.Property == IsActiveProperty || change.Property == IsVisibleProperty)
            {
                SyncSpinLoop();
            }
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            _isAttached = true;
            _hookedTopLevel = TopLevel.GetTopLevel(this);
            ModernMotion.ReducedMotionChanged += OnReducedMotionChanged;
            SyncSpinLoop();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            _isAttached = false;
            _hookedTopLevel = null;
            _lastTimestamp = 0;
            ModernMotion.ReducedMotionChanged -= OnReducedMotionChanged;
        }

        private void OnReducedMotionChanged(object? sender, bool _)
        {
            SyncSpinLoop();
        }

        private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
        {
            SyncSpinLoop();
        }

        private void SyncStrokeAppearance()
        {
            var brush = Foreground;
            var thickness = Math.Max(1.0, StrokeThickness);

            _trackRing.Stroke = brush;
            _trackRing.StrokeThickness = thickness;
            _trackRing.Opacity = Math.Clamp(TrackOpacity, 0.0, 1.0);

            _indicatorArc.Stroke = brush;
            _indicatorArc.StrokeThickness = thickness;
        }

        private bool ShouldSpin()
        {
            return _isAttached
                && IsActive
                && IsEffectivelyVisible
                && !ModernMotion.IsReducedMotion
                && ModernMotion.IsVisualHostVisible(this);
        }

        private void SyncSpinLoop()
        {
            if (!ShouldSpin())
            {
                _lastTimestamp = 0;
                if (ModernMotion.IsReducedMotion)
                {
                    _rotateTransform.Angle = 0.0;
                }

                return;
            }

            if (_frameRequested)
                return;

            var topLevel = TopLevel.GetTopLevel(this) ?? _hookedTopLevel;
            if (topLevel == null)
                return;

            _hookedTopLevel = topLevel;
            _lastTimestamp = Stopwatch.GetTimestamp();
            _frameRequested = true;
            topLevel.RequestAnimationFrame(OnAnimationFrame);
        }

        private void OnAnimationFrame(TimeSpan _)
        {
            _frameRequested = false;

            if (!ShouldSpin())
            {
                _lastTimestamp = 0;
                return;
            }

            var now = Stopwatch.GetTimestamp();
            if (_lastTimestamp != 0)
            {
                var dt = Math.Clamp(Stopwatch.GetElapsedTime(_lastTimestamp, now).TotalSeconds, 0.0, MaxDeltaSeconds);
                _rotateTransform.Angle = (_rotateTransform.Angle + DegreesPerSecond * dt) % 360.0;
            }

            _lastTimestamp = now;

            var topLevel = TopLevel.GetTopLevel(this) ?? _hookedTopLevel;
            if (topLevel == null)
                return;

            _hookedTopLevel = topLevel;
            _frameRequested = true;
            topLevel.RequestAnimationFrame(OnAnimationFrame);
        }
    }
}
