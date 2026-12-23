#nullable enable

using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using XIVLauncher.Avalonia.Motion;

namespace XIVLauncher.Avalonia.Controls
{
    /// <summary>
    /// 现代模式专用高帧率环形加载指示器：
    /// 优先通过 Avalonia 12 CompositionVisual 合成线程驱动旋转（UI 线程 0 帧唤醒、即使 UI 忙碌也满帧丝滑），
    /// 仅在合成层尚未就绪时短暂回退到 VSync 帧回调。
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

        private const double MaxDeltaSeconds = 0.05;
        private static readonly LinearEasing SharedLinearEasing = new();

        private readonly Ellipse _trackRing;
        private readonly Arc _indicatorArc;
        private readonly RotateTransform _rotateTransform;

        private bool _isAttached;
        private bool _compositorSpinning;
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
            else if (change.Property == IsActiveProperty
                || change.Property == IsVisibleProperty
                || change.Property == DegreesPerSecondProperty)
            {
                SyncSpinLoop();
            }
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var arranged = base.ArrangeOverride(finalSize);
            UpdateCompositorCenterPoint(arranged);
            return arranged;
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
            StopCompositorSpin();
            ModernMotion.ReducedMotionChanged -= OnReducedMotionChanged;
        }

        private void OnReducedMotionChanged(object? sender, bool _) => SyncSpinLoop();

        private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e) => SyncSpinLoop();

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

        private void UpdateCompositorCenterPoint(Size size)
        {
            var compVisual = ElementComposition.GetElementVisual(_indicatorArc);
            if (compVisual != null && size.Width > 0 && size.Height > 0)
                compVisual.CenterPoint = new Vector3D(size.Width * 0.5, size.Height * 0.5, 0.0);
        }

        private bool TryStartCompositorSpin()
        {
            var compVisual = ElementComposition.GetElementVisual(_indicatorArc);
            if (compVisual == null)
                return false;

            if (_compositorSpinning)
                return true;

            _rotateTransform.Angle = 0.0;
            var size = Bounds.Size;
            if (size.Width > 0 && size.Height > 0)
                compVisual.CenterPoint = new Vector3D(size.Width * 0.5, size.Height * 0.5, 0.0);

            var periodSeconds = 360.0 / Math.Max(30.0, DegreesPerSecond);
            var anim = compVisual.Compositor.CreateScalarKeyFrameAnimation();
            anim.Duration = TimeSpan.FromSeconds(periodSeconds);
            anim.IterationBehavior = AnimationIterationBehavior.Forever;
            anim.InsertKeyFrame(0.0f, 0.0f, SharedLinearEasing);
            anim.InsertKeyFrame(1.0f, (float)(Math.PI * 2.0), SharedLinearEasing);

            compVisual.StartAnimation("RotationAngle", anim);
            _compositorSpinning = true;
            return true;
        }

        private void StopCompositorSpin()
        {
            if (!_compositorSpinning)
                return;

            _compositorSpinning = false;
            var compVisual = ElementComposition.GetElementVisual(_indicatorArc);
            if (compVisual != null)
            {
                compVisual.StopAnimation("RotationAngle");
                compVisual.RotationAngle = 0.0f;
            }
        }

        private void SyncSpinLoop()
        {
            if (!ShouldSpin())
            {
                _lastTimestamp = 0;
                StopCompositorSpin();
                if (ModernMotion.IsReducedMotion)
                    _rotateTransform.Angle = 0.0;
                return;
            }

            if (TryStartCompositorSpin())
            {
                _lastTimestamp = 0;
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

            // 合成层就绪后立即升级至渲染线程动画并退出 UI 线程帧循环
            if (TryStartCompositorSpin())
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
