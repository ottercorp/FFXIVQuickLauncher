#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace XIVLauncher.Avalonia.Motion
{
    /// <summary>
    /// 现代模式统一动效曲线类型，确保全界面同类状态变化遵循同一套苹果式物理节奏。
    /// </summary>
    public enum ModernEasingKind
    {
        /// <summary>
        /// 标准空间位移/浮层/导航曲线 cubic-bezier(0.32, 0.72, 0, 1)：起手利落、收尾丝滑无过冲。
        /// </summary>
        AppleStandard,

        /// <summary>
        /// 微交互色彩/透明度曲线 cubic-bezier(0.25, 0.1, 0.25, 1)。
        /// </summary>
        MicroEase,

        /// <summary>
        /// 离场加速曲线 cubic-bezier(0.32, 0, 0.67, 0)：退场干脆利落不拖泥带水。
        /// </summary>
        ExitEase,

        /// <summary>
        /// 线性匀速（用于持续旋转等周期加载动效）。
        /// </summary>
        Linear,
    }

    /// <summary>
    /// 现代模式统一动效引擎：
    /// 1. 集中定义时长、曲线与系统“减少动态效果”检测；
    /// 2. 基于 VSync 帧回调驱动可打断、零逐帧分配的合成属性动画（Opacity / Translate / Scale / Rotate）；
    /// 3. 无活跃动画时零帧回调、零 CPU 占用。
    /// </summary>
    public static class ModernMotion
    {
        // ==================== 统一时长阶梯（克制、轻快，高频操作更短） ====================
        public static readonly TimeSpan FastMicroDuration = TimeSpan.FromMilliseconds(110);
        public static readonly TimeSpan MicroDuration = TimeSpan.FromMilliseconds(160);
        public static readonly TimeSpan ContentSwapDuration = TimeSpan.FromMilliseconds(200);
        public static readonly TimeSpan SurfaceExitDuration = TimeSpan.FromMilliseconds(165);
        public static readonly TimeSpan SurfaceEnterDuration = TimeSpan.FromMilliseconds(240);
        public static readonly TimeSpan StageDuration = TimeSpan.FromMilliseconds(280);
        public static readonly TimeSpan WallpaperDuration = TimeSpan.FromMilliseconds(300);
        public static readonly TimeSpan ReducedFadeDuration = TimeSpan.FromMilliseconds(90);

        private static bool _isReducedMotion = QuerySystemReducedMotion();
        private static bool? _reducedMotionOverride;

        /// <summary>
        /// 系统是否启用了“减少动态效果”（Windows 视觉效果 -> 动画效果关闭）。
        /// </summary>
        public static bool IsReducedMotion => _reducedMotionOverride ?? _isReducedMotion;

        /// <summary>
        /// 当系统“减少动态效果”状态变化时触发。
        /// </summary>
        public static event EventHandler<bool>? ReducedMotionChanged;

        /// <summary>
        /// 重新查询操作系统“减少动态效果”设置，若变化则通知现代界面实时同步。
        /// </summary>
        public static bool RefreshSystemReducedMotion()
        {
            var next = QuerySystemReducedMotion();
            if (next != _isReducedMotion)
            {
                _isReducedMotion = next;
                if (!_reducedMotionOverride.HasValue)
                    ReducedMotionChanged?.Invoke(null, next);
            }

            return IsReducedMotion;
        }

        /// <summary>
        /// 仅供自动化测试验证减少动态效果路径时使用，传 null 恢复系统值。
        /// </summary>
        internal static void SetReducedMotionOverrideForTesting(bool? value)
        {
            var before = IsReducedMotion;
            _reducedMotionOverride = value;
            var after = IsReducedMotion;
            if (before != after)
                ReducedMotionChanged?.Invoke(null, after);
        }

        /// <summary>
        /// 计算三次贝塞尔曲线在时间进度 t ∈ [0, 1] 下的缓动值（零分配牛顿迭代求解）。
        /// </summary>
        public static double EvaluateEasing(ModernEasingKind kind, double t)
        {
            if (t <= 0)
                return 0;
            if (t >= 1)
                return 1;

            return kind switch
            {
                ModernEasingKind.AppleStandard => EvaluateCubicBezier(0.32, 0.72, 0.0, 1.0, t),
                ModernEasingKind.MicroEase => EvaluateCubicBezier(0.25, 0.1, 0.25, 1.0, t),
                ModernEasingKind.ExitEase => EvaluateCubicBezier(0.32, 0.0, 0.67, 0.0, t),
                _ => t,
            };
        }

        private static double EvaluateCubicBezier(double x1, double y1, double x2, double y2, double x)
        {
            // 使用牛顿-拉夫逊法从 x 反解参数 u，再计算 y(u)
            var u = x;
            for (var i = 0; i < 6; i++)
            {
                var inv = 1.0 - u;
                var bx = 3.0 * inv * inv * u * x1 + 3.0 * inv * u * u * x2 + u * u * u;
                var err = bx - x;
                if (Math.Abs(err) < 1e-5)
                    break;

                var dx = 3.0 * inv * inv * x1 + 6.0 * inv * u * (x2 - x1) + 3.0 * u * u * (1.0 - x2);
                if (Math.Abs(dx) < 1e-6)
                    break;

                u = Math.Clamp(u - err / dx, 0.0, 1.0);
            }

            var oneMinusU = 1.0 - u;
            return 3.0 * oneMinusU * oneMinusU * u * y1
                 + 3.0 * oneMinusU * u * u * y2
                 + u * u * u;
        }

        /// <summary>
        /// 为目标控件确保挂载零分配的可变复合变换（Scale -> Rotate -> Translate），便于动画逐帧直接改值。
        /// </summary>
        public static ModernTransformSlot EnsureTransformSlot(Visual visual)
        {
            if (visual.RenderTransform is TransformGroup group
                && group.Children.Count == 3
                && group.Children[0] is ScaleTransform scale
                && group.Children[1] is RotateTransform rotate
                && group.Children[2] is TranslateTransform translate)
            {
                return new ModernTransformSlot(scale, rotate, translate);
            }

            var newScale = new ScaleTransform(1.0, 1.0);
            var newRotate = new RotateTransform(0.0);
            var newTranslate = new TranslateTransform(0.0, 0.0);

            visual.RenderTransformOrigin = RelativePoint.Center;
            visual.RenderTransform = new TransformGroup
            {
                Children =
                {
                    newScale,
                    newRotate,
                    newTranslate,
                }
            };

            return new ModernTransformSlot(newScale, newRotate, newTranslate);
        }

        /// <summary>
        /// 重置目标控件的位移/缩放/旋转至静止态并取消其正在进行的过渡动画。
        /// </summary>
        public static void ResetVisualState(Visual visual, double opacity = 1.0)
        {
            CancelVisualAnimations(visual);
            visual.Opacity = opacity;
            var slot = EnsureTransformSlot(visual);
            slot.Scale.ScaleX = 1.0;
            slot.Scale.ScaleY = 1.0;
            slot.Rotate.Angle = 0.0;
            slot.Translate.X = 0.0;
            slot.Translate.Y = 0.0;
        }

        /// <summary>
        /// 判断目标控件所在的顶层窗口当前是否处于可见且未最小化状态。
        /// 窗口隐藏（Hide）或最小化时控件仍在视觉树内，必须显式拦截以避免后台空跑帧动画。
        /// </summary>
        internal static bool IsVisualHostVisible(Visual visual)
        {
            return IsTopLevelEffectivelyVisible(TopLevel.GetTopLevel(visual));
        }

        private static bool IsTopLevelEffectivelyVisible(TopLevel? topLevel)
        {
            if (topLevel == null || !topLevel.IsVisible)
                return false;

            if (topLevel is Window window && window.WindowState == WindowState.Minimized)
                return false;

            return true;
        }

        /// <summary>
        /// 取消挂在指定控件上的全部在途动效。
        /// </summary>
        public static void CancelVisualAnimations(Visual visual)
        {
            TweenScheduler.Cancel(visual);
        }

        /// <summary>
        /// 以可打断方式将控件从“当前实时值”平滑过渡至目标合成状态。
        /// 在“减少动态效果”模式下自动跳过位移/缩放，仅保留极轻柔透明度过渡或直接落位。
        /// </summary>
        public static void AnimateTo(
            Visual visual,
            double? targetOpacity = null,
            double? targetTranslateX = null,
            double? targetTranslateY = null,
            double? targetScale = null,
            double? targetAngle = null,
            TimeSpan? duration = null,
            ModernEasingKind easing = ModernEasingKind.AppleStandard,
            Action? onCompleted = null)
        {
            var slot = EnsureTransformSlot(visual);
            var reduced = IsReducedMotion;

            var toOpacity = targetOpacity ?? visual.Opacity;
            var toX = reduced ? 0.0 : (targetTranslateX ?? slot.Translate.X);
            var toY = reduced ? 0.0 : (targetTranslateY ?? slot.Translate.Y);
            var toScale = reduced ? 1.0 : (targetScale ?? slot.Scale.ScaleX);
            var toAngle = reduced ? 0.0 : (targetAngle ?? slot.Rotate.Angle);

            var actualDuration = duration ?? SurfaceEnterDuration;
            if (reduced)
            {
                // 减少动态效果：立即归零空间变换，仅对透明度保留极短柔化（或直接落位）
                slot.Translate.X = 0.0;
                slot.Translate.Y = 0.0;
                slot.Scale.ScaleX = 1.0;
                slot.Scale.ScaleY = 1.0;
                slot.Rotate.Angle = 0.0;

                if (Math.Abs(visual.Opacity - toOpacity) < 0.005 || actualDuration <= TimeSpan.Zero)
                {
                    TweenScheduler.Cancel(visual);
                    visual.Opacity = toOpacity;
                    onCompleted?.Invoke();
                    return;
                }

                actualDuration = ReducedFadeDuration;
                easing = ModernEasingKind.MicroEase;
            }

            if (actualDuration <= TimeSpan.Zero || !IsVisualHostVisible(visual))
            {
                TweenScheduler.Cancel(visual);
                visual.Opacity = toOpacity;
                slot.Translate.X = toX;
                slot.Translate.Y = toY;
                slot.Scale.ScaleX = toScale;
                slot.Scale.ScaleY = toScale;
                slot.Rotate.Angle = toAngle;
                onCompleted?.Invoke();
                return;
            }

            var fromOpacity = visual.Opacity;
            var fromX = slot.Translate.X;
            var fromY = slot.Translate.Y;
            var fromScale = slot.Scale.ScaleX;
            var fromAngle = slot.Rotate.Angle;

            if (Math.Abs(fromOpacity - toOpacity) < 0.001
                && Math.Abs(fromX - toX) < 0.05
                && Math.Abs(fromY - toY) < 0.05
                && Math.Abs(fromScale - toScale) < 0.0005
                && Math.Abs(fromAngle - toAngle) < 0.05)
            {
                TweenScheduler.Cancel(visual);
                visual.Opacity = toOpacity;
                slot.Translate.X = toX;
                slot.Translate.Y = toY;
                slot.Scale.ScaleX = toScale;
                slot.Scale.ScaleY = toScale;
                slot.Rotate.Angle = toAngle;
                onCompleted?.Invoke();
                return;
            }

            TweenScheduler.Start(visual, new ActiveVisualTween(
                visual,
                slot,
                fromOpacity, toOpacity,
                fromX, toX,
                fromY, toY,
                fromScale, toScale,
                fromAngle, toAngle,
                actualDuration.TotalSeconds,
                easing,
                onCompleted));
        }

        /// <summary>
        /// 播放控件入场过渡：若控件当前隐藏则从指定起始姿态起跑；若正在退场中途被打断，则直接从当前半途姿态顺滑折返。
        /// </summary>
        public static void ShowSurface(
            Visual visual,
            double fromTranslateX = 0.0,
            double fromTranslateY = 10.0,
            double fromScale = 0.98,
            TimeSpan? duration = null,
            Action? onCompleted = null)
        {
            var wasVisible = visual.IsVisible;
            var slot = EnsureTransformSlot(visual);

            visual.IsVisible = true;
            if (visual is InputElement input)
                input.IsHitTestVisible = true;

            if (!wasVisible || visual.Opacity <= 0.01)
            {
                visual.Opacity = 0.0;
                if (!IsReducedMotion)
                {
                    slot.Translate.X = fromTranslateX;
                    slot.Translate.Y = fromTranslateY;
                    slot.Scale.ScaleX = fromScale;
                    slot.Scale.ScaleY = fromScale;
                }
                else
                {
                    slot.Translate.X = 0.0;
                    slot.Translate.Y = 0.0;
                    slot.Scale.ScaleX = 1.0;
                    slot.Scale.ScaleY = 1.0;
                }
            }

            AnimateTo(
                visual,
                targetOpacity: 1.0,
                targetTranslateX: 0.0,
                targetTranslateY: 0.0,
                targetScale: 1.0,
                duration: duration ?? SurfaceEnterDuration,
                easing: ModernEasingKind.AppleStandard,
                onCompleted: onCompleted);
        }

        /// <summary>
        /// 播放控件退场过渡：立即关闭命中测试（不阻塞用户下一次操作），退场结束后自动隐藏 IsVisible；
        /// 若中途再次 ShowSurface，则自然折返且不会误隐藏。
        /// </summary>
        public static void HideSurface(
            Visual visual,
            double toTranslateX = 0.0,
            double toTranslateY = 8.0,
            double toScale = 0.985,
            TimeSpan? duration = null,
            bool collapseOnComplete = true,
            Action? onCompleted = null)
        {
            if (visual is InputElement input)
                input.IsHitTestVisible = false;

            if (!visual.IsVisible)
            {
                onCompleted?.Invoke();
                return;
            }

            AnimateTo(
                visual,
                targetOpacity: 0.0,
                targetTranslateX: toTranslateX,
                targetTranslateY: toTranslateY,
                targetScale: toScale,
                duration: duration ?? SurfaceExitDuration,
                easing: ModernEasingKind.ExitEase,
                onCompleted: () =>
                {
                    if (collapseOnComplete)
                        visual.IsVisible = false;
                    onCompleted?.Invoke();
                });
        }

        /// <summary>
        /// 触发一次轻微的图标状态切换强调脉冲（如最大化/还原图标替换），不产生布局抖动。
        /// </summary>
        public static void PulseIconSwap(Visual icon)
        {
            if (IsReducedMotion || !IsVisualHostVisible(icon))
                return;

            var slot = EnsureTransformSlot(icon);
            slot.Scale.ScaleX = 0.82;
            slot.Scale.ScaleY = 0.82;
            icon.Opacity = 0.6;

            AnimateTo(
                icon,
                targetOpacity: 1.0,
                targetScale: 1.0,
                duration: MicroDuration,
                easing: ModernEasingKind.AppleStandard);
        }

        /// <summary>
        /// 触发或停止平滑的旋转加载循环（停止时自动滑行至最近的 360° 整数倍落定，不生硬跳回 0°）。
        /// </summary>
        public static void SetSpinning(Visual visual, bool isSpinning, double degreesPerSecond = 380.0, bool immediate = false)
        {
            if (IsReducedMotion || !IsVisualHostVisible(visual))
            {
                SpinScheduler.Stop(visual, immediate: true);
                return;
            }

            if (isSpinning)
                SpinScheduler.Start(visual, degreesPerSecond);
            else
                SpinScheduler.Stop(visual, immediate: immediate);
        }

        /// <summary>
        /// 控制轻微的呼吸透明度脉动（如启动游戏进行中的极光光泽）。
        /// </summary>
        public static void SetPulseOpacity(
            Visual visual,
            bool active,
            double minOpacity,
            double maxOpacity,
            double periodSeconds = 1.6,
            double? restoreOpacity = null,
            bool immediate = false)
        {
            var restOpacity = restoreOpacity ?? minOpacity;
            if (IsReducedMotion || !active || !IsVisualHostVisible(visual))
            {
                PulseScheduler.Stop(visual, restoreOpacity: restOpacity, immediate: immediate || !IsVisualHostVisible(visual));
                return;
            }

            PulseScheduler.Start(visual, minOpacity, maxOpacity, periodSeconds);
        }

        /// <summary>
        /// 控制图层按周期循环向右流动（重复图元实现无跳变回绕；基于 RenderTransform 零布局抖动）。
        /// </summary>
        public static void SetLoopingFlow(
            Visual visual,
            bool active,
            double cycleDistance,
            double periodSeconds,
            double phaseOffsetSeconds = 0.0)
        {
            if (IsReducedMotion || !active || !IsVisualHostVisible(visual))
            {
                FlowScheduler.Stop(visual);
                return;
            }

            FlowScheduler.Start(visual, cycleDistance, periodSeconds, phaseOffsetSeconds);
        }

        /// <summary>
        /// 暴露当前活跃动效数，供性能自测核对静止时是否为零。
        /// </summary>
        internal static int ActiveAnimationCount =>
            TweenScheduler.ActiveCount + SpinScheduler.ActiveCount + PulseScheduler.ActiveCount + FlowScheduler.ActiveCount;

        private static bool QuerySystemReducedMotion()
        {
#if WINDOWS
            try
            {
                // SPI_GETCLIENTAREAANIMATION (0x1042)：对应 Windows 设置 -> 辅助功能 -> 视觉效果 -> 动画效果
                var enabled = true;
                if (SystemParametersInfoW(0x1042, 0, ref enabled, 0))
                    return !enabled;
            }
            catch
            {
                // 查询失败时保持默认开启动效
            }
#endif
            return false;
        }

#if WINDOWS
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, ref bool pvParam, uint fWinIni);
#endif

        public readonly struct ModernTransformSlot
        {
            public ModernTransformSlot(ScaleTransform scale, RotateTransform rotate, TranslateTransform translate)
            {
                Scale = scale;
                Rotate = rotate;
                Translate = translate;
            }

            public ScaleTransform Scale { get; }
            public RotateTransform Rotate { get; }
            public TranslateTransform Translate { get; }
        }

        private sealed class ActiveVisualTween
        {
            private readonly Visual _visual;
            private readonly ModernTransformSlot _slot;
            private readonly double _fromOpacity, _toOpacity;
            private readonly double _fromX, _toX;
            private readonly double _fromY, _toY;
            private readonly double _fromScale, _toScale;
            private readonly double _fromAngle, _toAngle;
            private readonly double _durationSeconds;
            private readonly ModernEasingKind _easing;
            private readonly Action? _onCompleted;
            private readonly long _startTimestamp;

            public ActiveVisualTween(
                Visual visual,
                ModernTransformSlot slot,
                double fromOpacity, double toOpacity,
                double fromX, double toX,
                double fromY, double toY,
                double fromScale, double toScale,
                double fromAngle, double toAngle,
                double durationSeconds,
                ModernEasingKind easing,
                Action? onCompleted)
            {
                _visual = visual;
                _slot = slot;
                _fromOpacity = fromOpacity;
                _toOpacity = toOpacity;
                _fromX = fromX;
                _toX = toX;
                _fromY = fromY;
                _toY = toY;
                _fromScale = fromScale;
                _toScale = toScale;
                _fromAngle = fromAngle;
                _toAngle = toAngle;
                _durationSeconds = Math.Max(0.001, durationSeconds);
                _easing = easing;
                _onCompleted = onCompleted;
                _startTimestamp = Stopwatch.GetTimestamp();
            }

            public Visual Visual => _visual;

            public bool Step(long nowTimestamp)
            {
                var elapsed = Stopwatch.GetElapsedTime(_startTimestamp, nowTimestamp).TotalSeconds;
                var rawT = Math.Clamp(elapsed / _durationSeconds, 0.0, 1.0);
                var eased = EvaluateEasing(_easing, rawT);

                _visual.Opacity = Lerp(_fromOpacity, _toOpacity, eased);
                _slot.Translate.X = Lerp(_fromX, _toX, eased);
                _slot.Translate.Y = Lerp(_fromY, _toY, eased);
                var s = Lerp(_fromScale, _toScale, eased);
                _slot.Scale.ScaleX = s;
                _slot.Scale.ScaleY = s;
                _slot.Rotate.Angle = Lerp(_fromAngle, _toAngle, eased);

                return rawT >= 1.0;
            }

            public void SnapToEnd()
            {
                _visual.Opacity = _toOpacity;
                _slot.Translate.X = _toX;
                _slot.Translate.Y = _toY;
                _slot.Scale.ScaleX = _toScale;
                _slot.Scale.ScaleY = _toScale;
                _slot.Rotate.Angle = _toAngle;
            }

            public void Complete()
            {
                _onCompleted?.Invoke();
            }

            private static double Lerp(double a, double b, double t) => a + (b - a) * t;
        }

        /// <summary>
        /// 统一 VSync 帧调度器：按 TopLevel 合并所有活跃过渡动画，单帧单次回调，无动画时零开销。
        /// </summary>
        private static class TweenScheduler
        {
            private static readonly Dictionary<Visual, ActiveVisualTween> Active = new();
            private static readonly List<Visual> PendingFinish = new(8);
            private static readonly List<ActiveVisualTween> FinishCallbacks = new(8);
            private static TopLevel? _hookedTopLevel;
            private static bool _frameRequested;

            public static int ActiveCount => Active.Count;

            public static void Start(Visual visual, ActiveVisualTween tween)
            {
                Active[visual] = tween;
                EnsureFrameRequested(visual);
            }

            public static void Cancel(Visual visual)
            {
                Active.Remove(visual);
            }

            private static void EnsureFrameRequested(Visual hint)
            {
                if (_frameRequested)
                    return;

                var topLevel = TopLevel.GetTopLevel(hint) ?? _hookedTopLevel;
                if (topLevel == null)
                    return;

                _hookedTopLevel = topLevel;
                _frameRequested = true;
                topLevel.RequestAnimationFrame(OnFrame);
            }

            private static void OnFrame(TimeSpan _)
            {
                _frameRequested = false;
                if (Active.Count == 0)
                    return;

                var now = Stopwatch.GetTimestamp();
                PendingFinish.Clear();
                FinishCallbacks.Clear();

                Visual? nextHint = null;
                foreach (var pair in Active)
                {
                    var visual = pair.Key;
                    var tween = pair.Value;

                    if (TopLevel.GetTopLevel(visual) == null)
                    {
                        PendingFinish.Add(visual);
                        continue;
                    }

                    if (!IsVisualHostVisible(visual))
                    {
                        // 宿主窗口已隐藏或最小化：立即落位并触发收尾回调，避免隐藏期间持续空跑帧循环
                        tween.SnapToEnd();
                        PendingFinish.Add(visual);
                        FinishCallbacks.Add(tween);
                        continue;
                    }

                    if (tween.Step(now))
                    {
                        PendingFinish.Add(visual);
                        FinishCallbacks.Add(tween);
                    }
                    else
                    {
                        nextHint ??= visual;
                    }
                }

                for (var i = 0; i < PendingFinish.Count; i++)
                    Active.Remove(PendingFinish[i]);

                // 先移除再回调，确保回调内再次发起动画不会被误删
                for (var i = 0; i < FinishCallbacks.Count; i++)
                    FinishCallbacks[i].Complete();

                if (Active.Count > 0)
                {
                    if (nextHint == null)
                    {
                        foreach (var k in Active.Keys)
                        {
                            nextHint = k;
                            break;
                        }
                    }

                    if (nextHint != null)
                        EnsureFrameRequested(nextHint);
                }
            }
        }

        private static class SpinScheduler
        {
            private sealed class SpinState
            {
                public Visual Visual;
                public ModernTransformSlot Slot;
                public double DegreesPerSecond;
                public long LastTimestamp;

                public SpinState(Visual visual, ModernTransformSlot slot, double dps)
                {
                    Visual = visual;
                    Slot = slot;
                    DegreesPerSecond = dps;
                    LastTimestamp = Stopwatch.GetTimestamp();
                }
            }

            private static readonly Dictionary<Visual, SpinState> Active = new();
            private static readonly List<Visual> Detached = new(4);
            private static TopLevel? _hookedTopLevel;
            private static bool _frameRequested;

            public static int ActiveCount => Active.Count;

            public static void Start(Visual visual, double degreesPerSecond)
            {
                TweenScheduler.Cancel(visual);
                var slot = EnsureTransformSlot(visual);
                if (Active.TryGetValue(visual, out var existing))
                {
                    existing.DegreesPerSecond = degreesPerSecond;
                    return;
                }

                Active[visual] = new SpinState(visual, slot, degreesPerSecond);
                EnsureFrameRequested(visual);
            }

            public static void Stop(Visual visual, bool immediate)
            {
                var wasActive = Active.Remove(visual);
                var slot = EnsureTransformSlot(visual);
                if (immediate || !wasActive)
                {
                    slot.Rotate.Angle = 0.0;
                    return;
                }

                // 停止刷新时自然滑行完成当前剩余半圈并归零，不生硬跳回
                var current = slot.Rotate.Angle % 360.0;
                if (current < 0)
                    current += 360.0;

                slot.Rotate.Angle = current;
                var remaining = current < 1.0 ? 0.0 : (360.0 - current);
                if (remaining < 1.0)
                {
                    slot.Rotate.Angle = 0.0;
                    return;
                }

                var settleMs = Math.Clamp(remaining / 360.0 * 320.0, 120.0, 280.0);
                AnimateTo(
                    visual,
                    targetAngle: 360.0,
                    duration: TimeSpan.FromMilliseconds(settleMs),
                    easing: ModernEasingKind.AppleStandard,
                    onCompleted: () => slot.Rotate.Angle = 0.0);
            }

            private static void EnsureFrameRequested(Visual hint)
            {
                if (_frameRequested)
                    return;

                var topLevel = TopLevel.GetTopLevel(hint) ?? _hookedTopLevel;
                if (topLevel == null)
                    return;

                _hookedTopLevel = topLevel;
                _frameRequested = true;
                topLevel.RequestAnimationFrame(OnFrame);
            }

            private static void OnFrame(TimeSpan _)
            {
                _frameRequested = false;
                if (Active.Count == 0)
                    return;

                var now = Stopwatch.GetTimestamp();
                Detached.Clear();
                Visual? nextHint = null;

                foreach (var pair in Active)
                {
                    var state = pair.Value;
                    if (!IsVisualHostVisible(state.Visual))
                    {
                        Detached.Add(pair.Key);
                        continue;
                    }

                    var dt = Stopwatch.GetElapsedTime(state.LastTimestamp, now).TotalSeconds;
                    state.LastTimestamp = now;
                    state.Slot.Rotate.Angle = (state.Slot.Rotate.Angle + state.DegreesPerSecond * dt) % 360.0;
                    nextHint ??= state.Visual;
                }

                for (var i = 0; i < Detached.Count; i++)
                    Active.Remove(Detached[i]);

                if (Active.Count > 0 && nextHint != null)
                    EnsureFrameRequested(nextHint);
            }
        }

        private static class PulseScheduler
        {
            private sealed class PulseState
            {
                public Visual Visual;
                public double MinOpacity;
                public double MaxOpacity;
                public double PeriodSeconds;
                public long StartTimestamp;

                public PulseState(Visual visual, double minOpacity, double maxOpacity, double periodSeconds)
                {
                    Visual = visual;
                    MinOpacity = minOpacity;
                    MaxOpacity = maxOpacity;
                    PeriodSeconds = Math.Max(0.2, periodSeconds);
                    StartTimestamp = Stopwatch.GetTimestamp();
                }
            }

            private static readonly Dictionary<Visual, PulseState> Active = new();
            private static readonly List<Visual> Detached = new(4);
            private static TopLevel? _hookedTopLevel;
            private static bool _frameRequested;

            public static int ActiveCount => Active.Count;

            public static void Start(Visual visual, double minOpacity, double maxOpacity, double periodSeconds)
            {
                Active[visual] = new PulseState(visual, minOpacity, maxOpacity, periodSeconds);
                EnsureFrameRequested(visual);
            }

            public static void Stop(Visual visual, double restoreOpacity, bool immediate = false)
            {
                var wasActive = Active.Remove(visual);
                if (immediate || !IsVisualHostVisible(visual))
                {
                    TweenScheduler.Cancel(visual);
                    visual.Opacity = restoreOpacity;
                    return;
                }

                if (wasActive || Math.Abs(visual.Opacity - restoreOpacity) > 0.005)
                {
                    AnimateTo(visual, targetOpacity: restoreOpacity, duration: MicroDuration, easing: ModernEasingKind.MicroEase);
                }
            }

            private static void EnsureFrameRequested(Visual hint)
            {
                if (_frameRequested)
                    return;

                var topLevel = TopLevel.GetTopLevel(hint) ?? _hookedTopLevel;
                if (topLevel == null)
                    return;

                _hookedTopLevel = topLevel;
                _frameRequested = true;
                topLevel.RequestAnimationFrame(OnFrame);
            }

            private static void OnFrame(TimeSpan _)
            {
                _frameRequested = false;
                if (Active.Count == 0)
                    return;

                var now = Stopwatch.GetTimestamp();
                Detached.Clear();
                Visual? nextHint = null;

                foreach (var pair in Active)
                {
                    var state = pair.Value;
                    if (!IsVisualHostVisible(state.Visual))
                    {
                        Detached.Add(pair.Key);
                        continue;
                    }

                    var elapsed = Stopwatch.GetElapsedTime(state.StartTimestamp, now).TotalSeconds;
                    var wave = 0.5 - 0.5 * Math.Cos(elapsed / state.PeriodSeconds * Math.PI * 2.0);
                    state.Visual.Opacity = state.MinOpacity + (state.MaxOpacity - state.MinOpacity) * wave;
                    nextHint ??= state.Visual;
                }

                for (var i = 0; i < Detached.Count; i++)
                    Active.Remove(Detached[i]);

                if (Active.Count > 0 && nextHint != null)
                    EnsureFrameRequested(nextHint);
            }
        }

        private static class FlowScheduler
        {
            private sealed class FlowState
            {
                public Visual Visual;
                public ModernTransformSlot Slot;
                public double CycleDistance;
                public double PeriodSeconds;
                public double PhaseOffsetSeconds;
                public long StartTimestamp;

                public FlowState(
                    Visual visual,
                    ModernTransformSlot slot,
                    double cycleDistance,
                    double periodSeconds,
                    double phaseOffsetSeconds)
                {
                    Visual = visual;
                    Slot = slot;
                    CycleDistance = Math.Max(0.0, cycleDistance);
                    PeriodSeconds = Math.Max(0.2, periodSeconds);
                    PhaseOffsetSeconds = phaseOffsetSeconds;
                    StartTimestamp = Stopwatch.GetTimestamp();
                }
            }

            private static readonly Dictionary<Visual, FlowState> Active = new();
            private static readonly List<Visual> Detached = new(4);
            private static TopLevel? _hookedTopLevel;
            private static bool _frameRequested;

            public static int ActiveCount => Active.Count;

            public static void Start(
                Visual visual,
                double cycleDistance,
                double periodSeconds,
                double phaseOffsetSeconds)
            {
                var distance = Math.Max(0.0, cycleDistance);
                var period = Math.Max(0.2, periodSeconds);
                if (Active.TryGetValue(visual, out var existing))
                {
                    if (Math.Abs(existing.CycleDistance - distance) < 0.01
                        && Math.Abs(existing.PeriodSeconds - period) < 0.001
                        && Math.Abs(existing.PhaseOffsetSeconds - phaseOffsetSeconds) < 0.001)
                    {
                        EnsureFrameRequested(visual);
                        return;
                    }

                    Active.Remove(visual);
                }

                TweenScheduler.Cancel(visual);
                var slot = EnsureTransformSlot(visual);
                slot.Translate.Y = 0.0;
                slot.Translate.X = -distance;
                Active[visual] = new FlowState(visual, slot, distance, period, phaseOffsetSeconds);
                EnsureFrameRequested(visual);
            }

            public static void Stop(Visual visual)
            {
                Active.Remove(visual);
                if (visual.RenderTransform is TransformGroup group
                    && group.Children.Count == 3
                    && group.Children[2] is TranslateTransform translate)
                {
                    translate.X = 0.0;
                    translate.Y = 0.0;
                }
            }

            private static void EnsureFrameRequested(Visual hint)
            {
                if (_frameRequested)
                    return;

                var topLevel = TopLevel.GetTopLevel(hint) ?? _hookedTopLevel;
                if (topLevel == null)
                    return;

                _hookedTopLevel = topLevel;
                _frameRequested = true;
                topLevel.RequestAnimationFrame(OnFrame);
            }

            private static void OnFrame(TimeSpan _)
            {
                _frameRequested = false;
                if (Active.Count == 0)
                    return;

                var now = Stopwatch.GetTimestamp();
                Detached.Clear();
                Visual? nextHint = null;

                foreach (var pair in Active)
                {
                    var state = pair.Value;
                    if (!IsVisualHostVisible(state.Visual))
                    {
                        Detached.Add(pair.Key);
                        continue;
                    }

                    var elapsed = Stopwatch.GetElapsedTime(state.StartTimestamp, now).TotalSeconds + state.PhaseOffsetSeconds;
                    var progress = elapsed / state.PeriodSeconds % 1.0;
                    if (progress < 0.0)
                        progress += 1.0;
                    state.Slot.Translate.X = -state.CycleDistance * (1.0 - progress);
                    nextHint ??= state.Visual;
                }

                for (var i = 0; i < Detached.Count; i++)
                    Active.Remove(Detached[i]);

                if (Active.Count > 0 && nextHint != null)
                    EnsureFrameRequested(nextHint);
            }
        }
    }
}
