#nullable enable

using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using XIVLauncher.Avalonia.Motion;

namespace XIVLauncher.Avalonia.Controls
{
    /// <summary>
    /// 现代模式专用平滑展开/收起容器：
    /// 替代条件表单项与提示语的生硬 IsVisible 跳变，在展开与收起时同步插值高度、透明度与轻微纵向位移。
    /// 支持中途任意打断并平滑折返，收起态零占位、零命中测试、零帧回调；遵循系统“减少动态效果”。
    /// </summary>
    public sealed class SmoothReveal : Decorator
    {
        public static readonly StyledProperty<bool> IsRevealedProperty =
            AvaloniaProperty.Register<SmoothReveal, bool>(nameof(IsRevealed), defaultValue: true);

        public static readonly StyledProperty<double> SlideOffsetProperty =
            AvaloniaProperty.Register<SmoothReveal, double>(nameof(SlideOffset), defaultValue: 6.0);

        public static readonly StyledProperty<double> DurationMsProperty =
            AvaloniaProperty.Register<SmoothReveal, double>(nameof(DurationMs), defaultValue: 190.0);

        private readonly TranslateTransform _childTranslate = new();
        private double _progress = 1.0;
        private double _lastMeasuredHeight = double.NaN;
        private double _startProgress = 1.0;
        private double _targetProgress = 1.0;
        private long _startTimestamp;
        private double _activeDurationSeconds = 0.19;
        private bool _attached;
        private bool _animating;
        private bool _frameRequested;

        public SmoothReveal()
        {
            ClipToBounds = true;
        }

        public bool IsRevealed
        {
            get => GetValue(IsRevealedProperty);
            set => SetValue(IsRevealedProperty, value);
        }

        public double SlideOffset
        {
            get => GetValue(SlideOffsetProperty);
            set => SetValue(SlideOffsetProperty, value);
        }

        public double DurationMs
        {
            get => GetValue(DurationMsProperty);
            set => SetValue(DurationMsProperty, value);
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            _attached = true;
            // 首次挂载时直接落位到当前状态，避免初始界面出现多余展开动画
            SnapTo(IsRevealed ? 1.0 : 0.0);
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            _attached = false;
            _animating = false;
            _frameRequested = false;
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);

            if (change.Property == ChildProperty && change.NewValue is Visual newChild)
            {
                AttachChildVisual(newChild);
                ApplyProgressVisuals();
            }
            else if (change.Property == IsRevealedProperty)
            {
                var target = change.GetNewValue<bool>() ? 1.0 : 0.0;
                // 仅当本容器及其所有祖先与顶层窗口均实际可见时才播放展开/收起动效；
                // 在隐藏面板（如未打开的高级设置子页）内绑定初始化时直接静默落位，避免初次进入播放多余收起动画。
                if (!_attached || ModernMotion.IsReducedMotion || !ModernMotion.IsVisualEffectivelyActive(this))
                {
                    SnapTo(target);
                }
                else
                {
                    StartTransitionTo(target);
                }
            }
        }

        private void AttachChildVisual(Visual child)
        {
            if (child.RenderTransform == null)
            {
                child.RenderTransform = _childTranslate;
            }
        }

        private void SnapTo(double target)
        {
            _animating = false;
            _progress = target;
            _startProgress = target;
            _targetProgress = target;
            ApplyProgressVisuals();
            InvalidateMeasure();
        }

        private void StartTransitionTo(double target)
        {
            if (Math.Abs(_progress - target) < 0.001)
            {
                SnapTo(target);
                return;
            }

            _startProgress = _progress;
            _targetProgress = target;
            // 按剩余距离按比例缩短时长，确保快速反复切换时利落跟手
            var distance = Math.Abs(target - _startProgress);
            var baseSeconds = Math.Max(0.06, DurationMs / 1000.0);
            _activeDurationSeconds = Math.Max(0.08, baseSeconds * (0.45 + 0.55 * distance));
            _startTimestamp = Stopwatch.GetTimestamp();
            _animating = true;

            if (Child != null && target > 0.0)
            {
                Child.IsVisible = true;
            }

            ApplyProgressVisuals();
            InvalidateMeasure();
            RequestNextFrame();
        }

        private void RequestNextFrame()
        {
            if (_frameRequested || !_animating)
                return;

            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel == null || !ModernMotion.IsVisualHostVisible(this))
            {
                SnapTo(_targetProgress);
                return;
            }

            _frameRequested = true;
            topLevel.RequestAnimationFrame(OnAnimationFrame);
        }

        private void OnAnimationFrame(TimeSpan _)
        {
            _frameRequested = false;
            if (!_animating || !_attached)
                return;

            var elapsed = Stopwatch.GetElapsedTime(_startTimestamp).TotalSeconds;
            var rawT = Math.Clamp(elapsed / _activeDurationSeconds, 0.0, 1.0);
            var easing = _targetProgress > _startProgress
                ? ModernEasingKind.AppleStandard
                : ModernEasingKind.ExitEase;
            var eased = ModernMotion.EvaluateEasing(easing, rawT);

            _progress = _startProgress + (_targetProgress - _startProgress) * eased;
            ApplyProgressVisuals();

            // 仅当可见高度实际变化达到亚像素阈值时才触发 InvalidateMeasure，避免缓动尾段做无意义的全局重排
            var estimatedHeight = Child != null ? Child.DesiredSize.Height * _progress : 0.0;
            if (double.IsNaN(_lastMeasuredHeight) || Math.Abs(estimatedHeight - _lastMeasuredHeight) >= 0.4 || rawT >= 1.0)
            {
                _lastMeasuredHeight = estimatedHeight;
                InvalidateMeasure();
            }

            if (rawT >= 1.0)
            {
                _animating = false;
                _progress = _targetProgress;
                _lastMeasuredHeight = double.NaN;
                ApplyProgressVisuals();
                InvalidateMeasure();
            }
            else
            {
                RequestNextFrame();
            }
        }

        private void ApplyProgressVisuals()
        {
            var isOpen = _progress > 0.001;
            IsHitTestVisible = _targetProgress > 0.5 && _progress > 0.35;

            if (Child == null)
                return;

            AttachChildVisual(Child);
            Child.IsVisible = isOpen;
            if (!isOpen)
            {
                Child.Opacity = 0.0;
                _childTranslate.Y = 0.0;
                return;
            }

            // 透明度略快于高度到位，避免裁切边缘出现生硬遮挡感
            Child.Opacity = Math.Clamp(_progress * 1.15, 0.0, 1.0);
            _childTranslate.Y = ModernMotion.IsReducedMotion
                ? 0.0
                : -(1.0 - _progress) * SlideOffset;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            if (Child == null || _progress <= 0.001)
                return default;

            Child.Measure(availableSize);
            var desired = Child.DesiredSize;
            var scaledHeight = Math.Max(0.0, desired.Height * _progress);
            return new Size(desired.Width, scaledHeight);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            if (Child == null || _progress <= 0.001)
                return default;

            // 以子元素自然高度排布并通过本容器 ClipToBounds 裁切，避免内部控件被压扁变形
            var childHeight = Math.Max(finalSize.Height, Child.DesiredSize.Height);
            Child.Arrange(new Rect(0, 0, finalSize.Width, childHeight));
            return finalSize;
        }
    }
}
