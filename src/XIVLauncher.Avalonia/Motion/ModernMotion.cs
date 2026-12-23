#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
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
    /// 现代模式统一动效引擎（Phase 3 合成线程增强版）：
    /// 1. 持续循环动效（极光流光 Flow、呼吸脉动 Pulse）优先直接下沉到 Avalonia 12 CompositionVisual 合成线程，
    ///    运行期间 UI 线程 0 帧唤醒、0 托管对象分配；
    /// 2. 其余可打断交互补间收口到按 TopLevel 弱引用隔离的单一 VSync 帧调度器，彻底根除多 TopLevel 互相覆盖与 PopupRoot 泄漏；
    /// 3. 补间写入采用脏通道位掩码，仅更新实际变化的属性，避免纯透明度过渡触发多余 TransformGroup 失效。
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

        private static readonly LinearEasing SharedLinearEasing = new();
        private static readonly SineEaseInOut SharedSineEaseInOut = new();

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

        private static bool TryGetTransformSlot(Visual visual, out ModernTransformSlot slot)
        {
            if (visual.RenderTransform is TransformGroup group
                && group.Children.Count == 3
                && group.Children[0] is ScaleTransform scale
                && group.Children[1] is RotateTransform rotate
                && group.Children[2] is TranslateTransform translate)
            {
                slot = new ModernTransformSlot(scale, rotate, translate);
                return true;
            }

            slot = default;
            return false;
        }

        /// <summary>
        /// 重置目标控件的位移/缩放/旋转至静止态并取消其正在进行的过渡动画。
        /// </summary>
        public static void ResetVisualState(Visual visual, double opacity = 1.0)
        {
            CancelVisualAnimations(visual);
            visual.Opacity = opacity;
            if (TryGetTransformSlot(visual, out var slot))
            {
                slot.Scale.ScaleX = 1.0;
                slot.Scale.ScaleY = 1.0;
                slot.Rotate.Angle = 0.0;
                slot.Translate.X = 0.0;
                slot.Translate.Y = 0.0;
            }
        }

        /// <summary>
        /// 判断目标控件所在的顶层窗口当前是否处于可见且未最小化状态。
        /// </summary>
        internal static bool IsVisualHostVisible(Visual visual)
        {
            return IsTopLevelEffectivelyVisible(TopLevel.GetTopLevel(visual));
        }

        /// <summary>
        /// 判断目标控件本身及其所有祖先与顶层窗口是否全部可见（用于持续性循环动效，避免隐藏子页空跑帧回调）。
        /// </summary>
        internal static bool IsVisualEffectivelyActive(Visual visual)
        {
            return visual.IsEffectivelyVisible && IsVisualHostVisible(visual);
        }

        internal static bool IsTopLevelEffectivelyVisible(TopLevel? topLevel)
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
            UnifiedFrameScheduler.CancelTween(visual);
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
            var reduced = IsReducedMotion;
            var hasExistingSlot = TryGetTransformSlot(visual, out var slot);
            var needsTransform = !reduced && (targetTranslateX.HasValue || targetTranslateY.HasValue || targetScale.HasValue || targetAngle.HasValue);

            if (needsTransform && !hasExistingSlot)
            {
                slot = EnsureTransformSlot(visual);
                hasExistingSlot = true;
            }

            var fromOpacity = visual.Opacity;
            var fromX = hasExistingSlot ? slot.Translate.X : 0.0;
            var fromY = hasExistingSlot ? slot.Translate.Y : 0.0;
            var fromScale = hasExistingSlot ? slot.Scale.ScaleX : 1.0;
            var fromAngle = hasExistingSlot ? slot.Rotate.Angle : 0.0;

            var toOpacity = targetOpacity ?? fromOpacity;
            var toX = reduced ? 0.0 : (targetTranslateX ?? fromX);
            var toY = reduced ? 0.0 : (targetTranslateY ?? fromY);
            var toScale = reduced ? 1.0 : (targetScale ?? fromScale);
            var toAngle = reduced ? 0.0 : (targetAngle ?? fromAngle);

            var actualDuration = duration ?? SurfaceEnterDuration;
            if (reduced)
            {
                if (hasExistingSlot)
                {
                    slot.Translate.X = 0.0;
                    slot.Translate.Y = 0.0;
                    slot.Scale.ScaleX = 1.0;
                    slot.Scale.ScaleY = 1.0;
                    slot.Rotate.Angle = 0.0;
                }

                if (Math.Abs(fromOpacity - toOpacity) < 0.005 || actualDuration <= TimeSpan.Zero)
                {
                    UnifiedFrameScheduler.CancelTween(visual);
                    visual.Opacity = toOpacity;
                    onCompleted?.Invoke();
                    return;
                }

                actualDuration = ReducedFadeDuration;
                easing = ModernEasingKind.MicroEase;
            }

            var topLevel = TopLevel.GetTopLevel(visual);
            if (actualDuration <= TimeSpan.Zero || !IsTopLevelEffectivelyVisible(topLevel))
            {
                UnifiedFrameScheduler.CancelTween(visual);
                visual.Opacity = toOpacity;
                if (hasExistingSlot)
                {
                    slot.Translate.X = toX;
                    slot.Translate.Y = toY;
                    slot.Scale.ScaleX = toScale;
                    slot.Scale.ScaleY = toScale;
                    slot.Rotate.Angle = toAngle;
                }

                onCompleted?.Invoke();
                return;
            }

            // 仅标记实际发生变化的通道，避免纯 Opacity 动画每帧触发 5 次无意义的 TransformGroup 失效
            var channels = AnimChannels.None;
            if (Math.Abs(fromOpacity - toOpacity) >= 0.001)
                channels |= AnimChannels.Opacity;
            if (Math.Abs(fromX - toX) >= 0.05)
                channels |= AnimChannels.TranslateX;
            if (Math.Abs(fromY - toY) >= 0.05)
                channels |= AnimChannels.TranslateY;
            if (Math.Abs(fromScale - toScale) >= 0.0005)
                channels |= AnimChannels.Scale;
            if (Math.Abs(fromAngle - toAngle) >= 0.05)
                channels |= AnimChannels.Rotate;

            if (channels == AnimChannels.None)
            {
                UnifiedFrameScheduler.CancelTween(visual);
                visual.Opacity = toOpacity;
                if (hasExistingSlot)
                {
                    slot.Translate.X = toX;
                    slot.Translate.Y = toY;
                    slot.Scale.ScaleX = toScale;
                    slot.Scale.ScaleY = toScale;
                    slot.Rotate.Angle = toAngle;
                }

                onCompleted?.Invoke();
                return;
            }

            if ((channels & AnimChannels.TransformMask) != 0 && !hasExistingSlot)
                slot = EnsureTransformSlot(visual);

            UnifiedFrameScheduler.StartTween(
                visual,
                topLevel!,
                new ActiveVisualTween(
                    visual,
                    slot,
                    channels,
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
            var hasTransform = Math.Abs(fromTranslateX) > 0.05 || Math.Abs(fromTranslateY) > 0.05 || Math.Abs(fromScale - 1.0) > 0.0005;
            ModernTransformSlot slot = default;
            var hasSlot = TryGetTransformSlot(visual, out slot);
            if (!hasSlot && hasTransform && !IsReducedMotion)
            {
                slot = EnsureTransformSlot(visual);
                hasSlot = true;
            }

            visual.IsVisible = true;
            if (visual is InputElement input)
                input.IsHitTestVisible = true;

            if (!wasVisible || visual.Opacity <= 0.01)
            {
                visual.Opacity = 0.0;
                if (hasSlot)
                {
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
            }

            AnimateTo(
                visual,
                targetOpacity: 1.0,
                targetTranslateX: hasSlot ? 0.0 : null,
                targetTranslateY: hasSlot ? 0.0 : null,
                targetScale: hasSlot ? 1.0 : null,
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

            var hasTransform = Math.Abs(toTranslateX) > 0.05 || Math.Abs(toTranslateY) > 0.05 || Math.Abs(toScale - 1.0) > 0.0005;
            AnimateTo(
                visual,
                targetOpacity: 0.0,
                targetTranslateX: hasTransform ? toTranslateX : null,
                targetTranslateY: hasTransform ? toTranslateY : null,
                targetScale: hasTransform ? toScale : null,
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
            if (IsReducedMotion || !IsVisualEffectivelyActive(visual))
            {
                UnifiedFrameScheduler.StopSpin(visual, immediate: true);
                return;
            }

            if (isSpinning)
            {
                var topLevel = TopLevel.GetTopLevel(visual);
                if (topLevel != null)
                    UnifiedFrameScheduler.StartSpin(visual, topLevel, degreesPerSecond);
            }
            else
            {
                UnifiedFrameScheduler.StopSpin(visual, immediate: immediate);
            }
        }

        /// <summary>
        /// 控制轻微的呼吸透明度脉动（如启动游戏进行中的极光光泽）。
        /// 优先通过 Avalonia 12 CompositionVisual 合成线程执行，UI 线程 0 帧唤醒。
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
            if (IsReducedMotion || !active || !IsVisualEffectivelyActive(visual))
            {
                CompositorLoopRegistry.StopPulse(visual, restOpacity, immediate);
                UnifiedFrameScheduler.StopPulse(visual, restOpacity, immediate: immediate || !IsVisualEffectivelyActive(visual));
                return;
            }

            if (CompositorLoopRegistry.TryStartPulse(visual, minOpacity, maxOpacity, periodSeconds))
            {
                UnifiedFrameScheduler.StopPulse(visual, restOpacity, immediate: true);
                return;
            }

            var topLevel = TopLevel.GetTopLevel(visual);
            if (topLevel != null)
                UnifiedFrameScheduler.StartPulse(visual, topLevel, minOpacity, maxOpacity, periodSeconds);
        }

        /// <summary>
        /// 控制图层按周期循环向右流动（重复图元实现无跳变回绕）。
        /// 优先直接运行于 Avalonia 12 CompositionVisual 合成线程，待机期间 UI 线程 0 帧唤醒、0 CPU 消耗。
        /// </summary>
        public static void SetLoopingFlow(
            Visual visual,
            bool active,
            double cycleDistance,
            double periodSeconds,
            double phaseOffsetSeconds = 0.0)
        {
            if (IsReducedMotion || !active || !IsVisualEffectivelyActive(visual))
            {
                CompositorLoopRegistry.StopFlow(visual);
                UnifiedFrameScheduler.StopFlow(visual);
                return;
            }

            if (CompositorLoopRegistry.TryStartFlow(visual, cycleDistance, periodSeconds, phaseOffsetSeconds))
            {
                UnifiedFrameScheduler.StopFlow(visual);
                return;
            }

            var topLevel = TopLevel.GetTopLevel(visual);
            if (topLevel != null)
                UnifiedFrameScheduler.StartFlow(visual, topLevel, cycleDistance, periodSeconds, phaseOffsetSeconds);
        }

        /// <summary>
        /// 暴露当前 UI 线程托管活跃动效数（合成线程动画不唤醒 UI 线程），供性能自测核对静止时是否为零。
        /// </summary>
        internal static int ActiveAnimationCount => UnifiedFrameScheduler.TotalActiveCount;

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

        [Flags]
        private enum AnimChannels : byte
        {
            None = 0,
            Opacity = 1 << 0,
            TranslateX = 1 << 1,
            TranslateY = 1 << 2,
            Scale = 1 << 3,
            Rotate = 1 << 4,
            TransformMask = TranslateX | TranslateY | Scale | Rotate,
        }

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

        /// <summary>
        /// Avalonia 12 CompositionVisual 合成线程持续动画注册表：
        /// 将常驻极光流光（Offset）与呼吸光晕（Opacity）完全下沉至渲染合成线程，UI 线程待机 0 唤醒。
        /// </summary>
        private static class CompositorLoopRegistry
        {
            private sealed class FlowConfig
            {
                public double CycleDistance;
                public double PeriodSeconds;
                public double PhaseOffsetSeconds;
                public double BaseY;
                public bool Active;
            }

            private sealed class PulseConfig
            {
                public double MinOpacity;
                public double MaxOpacity;
                public double PeriodSeconds;
                public bool Active;
            }

            private static readonly ConditionalWeakTable<Visual, FlowConfig> FlowConfigs = new();
            private static readonly ConditionalWeakTable<Visual, PulseConfig> PulseConfigs = new();

            public static bool TryStartFlow(Visual visual, double cycleDistance, double periodSeconds, double phaseOffsetSeconds)
            {
                // 等待首次布局完成（Bounds.Width > 0），确保读取到准确的垂直居中偏移 Bounds.Y
                if (visual.Bounds.Width <= 0)
                    return false;

                var compVisual = ElementComposition.GetElementVisual(visual);
                if (compVisual == null)
                    return false;

                var distance = Math.Max(0.0, cycleDistance);
                var period = Math.Max(0.2, periodSeconds);
                var baseY = visual.Bounds.Y;
                var baseZ = compVisual.Offset.Z;
                var cfg = FlowConfigs.GetOrCreateValue(visual);
                if (cfg.Active
                    && Math.Abs(cfg.CycleDistance - distance) < 0.01
                    && Math.Abs(cfg.PeriodSeconds - period) < 0.001
                    && Math.Abs(cfg.PhaseOffsetSeconds - phaseOffsetSeconds) < 0.001
                    && Math.Abs(cfg.BaseY - baseY) < 0.5)
                {
                    return true;
                }

                // 清理可能残留的托管 TranslateTransform，避免与合成层 Offset 双重位移
                if (TryGetTransformSlot(visual, out var slot))
                {
                    slot.Translate.X = 0.0;
                    slot.Translate.Y = 0.0;
                }

                var compositor = compVisual.Compositor;
                var anim = compositor.CreateVector3DKeyFrameAnimation();
                anim.Duration = TimeSpan.FromSeconds(period);
                anim.IterationBehavior = AnimationIterationBehavior.Forever;

                var phaseProgress = ((phaseOffsetSeconds / period) % 1.0 + 1.0) % 1.0;

                if (phaseProgress <= 0.001 || phaseProgress >= 0.999)
                {
                    anim.InsertKeyFrame(0.0f, new Vector3D(-distance, baseY, baseZ), SharedLinearEasing);
                    anim.InsertKeyFrame(1.0f, new Vector3D(0.0, baseY, baseZ), SharedLinearEasing);
                }
                else
                {
                    // 用分段线性关键帧在合成线程精确还原相位偏移，实现双层不同相位无缝回绕
                    var startX = -distance * (1.0 - phaseProgress);
                    var wrapPoint = (float)(1.0 - phaseProgress);
                    var preWrap = Math.Max(0.0005f, wrapPoint - 0.0005f);
                    anim.InsertKeyFrame(0.0f, new Vector3D(startX, baseY, baseZ), SharedLinearEasing);
                    anim.InsertKeyFrame(preWrap, new Vector3D(0.0, baseY, baseZ), SharedLinearEasing);
                    anim.InsertKeyFrame(wrapPoint, new Vector3D(-distance, baseY, baseZ), SharedLinearEasing);
                    anim.InsertKeyFrame(1.0f, new Vector3D(startX, baseY, baseZ), SharedLinearEasing);
                }

                compVisual.StartAnimation("Offset", anim);
                cfg.CycleDistance = distance;
                cfg.PeriodSeconds = period;
                cfg.PhaseOffsetSeconds = phaseOffsetSeconds;
                cfg.BaseY = baseY;
                cfg.Active = true;
                return true;
            }

            public static void StopFlow(Visual visual)
            {
                if (!FlowConfigs.TryGetValue(visual, out var cfg) || !cfg.Active)
                    return;

                cfg.Active = false;
                var compVisual = ElementComposition.GetElementVisual(visual);
                if (compVisual != null)
                {
                    compVisual.StopAnimation("Offset");
                    compVisual.Offset = new Vector3D(0.0, compVisual.Offset.Y, compVisual.Offset.Z);
                }
            }

            public static bool TryStartPulse(Visual visual, double minOpacity, double maxOpacity, double periodSeconds)
            {
                var compVisual = ElementComposition.GetElementVisual(visual);
                if (compVisual == null)
                    return false;

                var period = Math.Max(0.2, periodSeconds);
                var cfg = PulseConfigs.GetOrCreateValue(visual);
                if (cfg.Active
                    && Math.Abs(cfg.MinOpacity - minOpacity) < 0.001
                    && Math.Abs(cfg.MaxOpacity - maxOpacity) < 0.001
                    && Math.Abs(cfg.PeriodSeconds - period) < 0.001)
                {
                    return true;
                }

                var compositor = compVisual.Compositor;
                var anim = compositor.CreateScalarKeyFrameAnimation();
                anim.Duration = TimeSpan.FromSeconds(period * 0.5);
                anim.Direction = PlaybackDirection.Alternate;
                anim.IterationBehavior = AnimationIterationBehavior.Forever;
                anim.InsertKeyFrame(0.0f, (float)minOpacity, SharedSineEaseInOut);
                anim.InsertKeyFrame(1.0f, (float)maxOpacity, SharedSineEaseInOut);

                compVisual.StartAnimation("Opacity", anim);
                cfg.MinOpacity = minOpacity;
                cfg.MaxOpacity = maxOpacity;
                cfg.PeriodSeconds = period;
                cfg.Active = true;
                return true;
            }

            public static void StopPulse(Visual visual, double restoreOpacity, bool immediate)
            {
                if (!PulseConfigs.TryGetValue(visual, out var cfg) || !cfg.Active)
                    return;

                cfg.Active = false;
                var compVisual = ElementComposition.GetElementVisual(visual);
                if (compVisual != null)
                {
                    compVisual.StopAnimation("Opacity");
                    compVisual.Opacity = (float)restoreOpacity;
                }

                if (immediate || !IsVisualHostVisible(visual))
                {
                    visual.Opacity = restoreOpacity;
                }
                else
                {
                    AnimateTo(visual, targetOpacity: restoreOpacity, duration: MicroDuration, easing: ModernEasingKind.MicroEase);
                }
            }
        }

        private sealed class ActiveVisualTween
        {
            private readonly Visual _visual;
            private readonly ModernTransformSlot _slot;
            private readonly AnimChannels _channels;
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
                AnimChannels channels,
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
                _channels = channels;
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

            public bool Step(long nowTimestamp)
            {
                var elapsed = Stopwatch.GetElapsedTime(_startTimestamp, nowTimestamp).TotalSeconds;
                var rawT = Math.Clamp(elapsed / _durationSeconds, 0.0, 1.0);
                var eased = EvaluateEasing(_easing, rawT);

                if ((_channels & AnimChannels.Opacity) != 0)
                    _visual.Opacity = Lerp(_fromOpacity, _toOpacity, eased);
                if ((_channels & AnimChannels.TranslateX) != 0)
                    _slot.Translate.X = Lerp(_fromX, _toX, eased);
                if ((_channels & AnimChannels.TranslateY) != 0)
                    _slot.Translate.Y = Lerp(_fromY, _toY, eased);
                if ((_channels & AnimChannels.Scale) != 0)
                {
                    var s = Lerp(_fromScale, _toScale, eased);
                    _slot.Scale.ScaleX = s;
                    _slot.Scale.ScaleY = s;
                }
                if ((_channels & AnimChannels.Rotate) != 0)
                    _slot.Rotate.Angle = Lerp(_fromAngle, _toAngle, eased);

                return rawT >= 1.0;
            }

            public void SnapToEnd()
            {
                if ((_channels & AnimChannels.Opacity) != 0)
                    _visual.Opacity = _toOpacity;
                if ((_channels & AnimChannels.TranslateX) != 0)
                    _slot.Translate.X = _toX;
                if ((_channels & AnimChannels.TranslateY) != 0)
                    _slot.Translate.Y = _toY;
                if ((_channels & AnimChannels.Scale) != 0)
                {
                    _slot.Scale.ScaleX = _toScale;
                    _slot.Scale.ScaleY = _toScale;
                }
                if ((_channels & AnimChannels.Rotate) != 0)
                    _slot.Rotate.Angle = _toAngle;
            }

            public void Complete() => _onCompleted?.Invoke();

            private static double Lerp(double a, double b, double t) => a + (b - a) * t;
        }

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

        private sealed class FlowState
        {
            public Visual Visual;
            public ModernTransformSlot Slot;
            public double CycleDistance;
            public double PeriodSeconds;
            public double PhaseOffsetSeconds;
            public long StartTimestamp;

            public FlowState(Visual visual, ModernTransformSlot slot, double cycleDistance, double periodSeconds, double phaseOffsetSeconds)
            {
                Visual = visual;
                Slot = slot;
                CycleDistance = Math.Max(0.0, cycleDistance);
                PeriodSeconds = Math.Max(0.2, periodSeconds);
                PhaseOffsetSeconds = phaseOffsetSeconds;
                StartTimestamp = Stopwatch.GetTimestamp();
            }
        }

        /// <summary>
        /// 按 TopLevel 弱引用隔离的统一 VSync 帧调度器：
        /// 单 TopLevel 仅挂一个 RequestAnimationFrame 回调，合并推进所有活跃托管补间，零 PopupRoot 泄漏。
        /// </summary>
        private static class UnifiedFrameScheduler
        {
            private sealed class TopLevelDriver
            {
                private readonly WeakReference<TopLevel> _topLevelRef;
                private readonly Dictionary<Visual, ActiveVisualTween> _tweens = new();
                private readonly Dictionary<Visual, SpinState> _spins = new();
                private readonly Dictionary<Visual, PulseState> _pulses = new();
                private readonly Dictionary<Visual, FlowState> _flows = new();
                private readonly List<Visual> _pendingRemove = new(8);
                private readonly List<ActiveVisualTween> _finishCallbacks = new(8);
                private bool _frameRequested;

                public TopLevelDriver(TopLevel topLevel)
                {
                    _topLevelRef = new WeakReference<TopLevel>(topLevel);
                }

                public int ActiveCount => _tweens.Count + _spins.Count + _pulses.Count + _flows.Count;

                public void SetTween(Visual visual, ActiveVisualTween tween)
                {
                    _tweens[visual] = tween;
                    RequestFrameIfNeeded();
                }

                public bool RemoveTween(Visual visual) => _tweens.Remove(visual);

                public void SetSpin(Visual visual, double dps)
                {
                    _tweens.Remove(visual);
                    var slot = EnsureTransformSlot(visual);
                    if (_spins.TryGetValue(visual, out var existing))
                    {
                        existing.DegreesPerSecond = dps;
                    }
                    else
                    {
                        _spins[visual] = new SpinState(visual, slot, dps);
                    }

                    RequestFrameIfNeeded();
                }

                public bool RemoveSpin(Visual visual) => _spins.Remove(visual);

                public void SetPulse(Visual visual, double minOpacity, double maxOpacity, double periodSeconds)
                {
                    _pulses[visual] = new PulseState(visual, minOpacity, maxOpacity, periodSeconds);
                    RequestFrameIfNeeded();
                }

                public bool RemovePulse(Visual visual) => _pulses.Remove(visual);

                public void SetFlow(Visual visual, double distance, double period, double phaseOffset)
                {
                    if (_flows.TryGetValue(visual, out var existing)
                        && Math.Abs(existing.CycleDistance - distance) < 0.01
                        && Math.Abs(existing.PeriodSeconds - period) < 0.001
                        && Math.Abs(existing.PhaseOffsetSeconds - phaseOffset) < 0.001)
                    {
                        RequestFrameIfNeeded();
                        return;
                    }

                    _tweens.Remove(visual);
                    var slot = EnsureTransformSlot(visual);
                    slot.Translate.Y = 0.0;
                    slot.Translate.X = -distance;
                    _flows[visual] = new FlowState(visual, slot, distance, period, phaseOffset);
                    RequestFrameIfNeeded();
                }

                public bool RemoveFlow(Visual visual) => _flows.Remove(visual);

                private void RequestFrameIfNeeded()
                {
                    if (_frameRequested || ActiveCount == 0)
                        return;

                    if (!_topLevelRef.TryGetTarget(out var topLevel))
                    {
                        ClearAll();
                        return;
                    }

                    _frameRequested = true;
                    topLevel.RequestAnimationFrame(OnFrame);
                }

                private void ClearAll()
                {
                    _tweens.Clear();
                    _spins.Clear();
                    _pulses.Clear();
                    _flows.Clear();
                }

                private void OnFrame(TimeSpan _)
                {
                    _frameRequested = false;
                    if (ActiveCount == 0)
                        return;

                    if (!_topLevelRef.TryGetTarget(out var topLevel))
                    {
                        ClearAll();
                        return;
                    }

                    var hostVisible = IsTopLevelEffectivelyVisible(topLevel);
                    var now = Stopwatch.GetTimestamp();

                    // 1. 推进一次性补间
                    if (_tweens.Count > 0)
                    {
                        _pendingRemove.Clear();
                        _finishCallbacks.Clear();

                        foreach (var pair in _tweens)
                        {
                            var visual = pair.Key;
                            var tween = pair.Value;
                            if (!visual.IsAttachedToVisualTree())
                            {
                                _pendingRemove.Add(visual);
                                continue;
                            }

                            if (!hostVisible)
                            {
                                tween.SnapToEnd();
                                _pendingRemove.Add(visual);
                                _finishCallbacks.Add(tween);
                                continue;
                            }

                            if (tween.Step(now))
                            {
                                _pendingRemove.Add(visual);
                                _finishCallbacks.Add(tween);
                            }
                        }

                        for (var i = 0; i < _pendingRemove.Count; i++)
                        {
                            var v = _pendingRemove[i];
                            _tweens.Remove(v);
                            VisualToDriver.Remove(v);
                        }

                        for (var i = 0; i < _finishCallbacks.Count; i++)
                            _finishCallbacks[i].Complete();
                    }

                    // 2. 推进旋转加载
                    if (_spins.Count > 0)
                    {
                        _pendingRemove.Clear();
                        foreach (var pair in _spins)
                        {
                            var state = pair.Value;
                            if (!hostVisible || !state.Visual.IsEffectivelyVisible || !state.Visual.IsAttachedToVisualTree())
                            {
                                _pendingRemove.Add(pair.Key);
                                continue;
                            }

                            var dt = Stopwatch.GetElapsedTime(state.LastTimestamp, now).TotalSeconds;
                            state.LastTimestamp = now;
                            state.Slot.Rotate.Angle = (state.Slot.Rotate.Angle + state.DegreesPerSecond * dt) % 360.0;
                        }

                        for (var i = 0; i < _pendingRemove.Count; i++)
                            _spins.Remove(_pendingRemove[i]);
                    }

                    // 3. 推进降级呼吸脉动
                    if (_pulses.Count > 0)
                    {
                        _pendingRemove.Clear();
                        foreach (var pair in _pulses)
                        {
                            var state = pair.Value;
                            if (!hostVisible || !state.Visual.IsEffectivelyVisible || !state.Visual.IsAttachedToVisualTree())
                            {
                                _pendingRemove.Add(pair.Key);
                                continue;
                            }

                            var elapsed = Stopwatch.GetElapsedTime(state.StartTimestamp, now).TotalSeconds;
                            var wave = 0.5 - 0.5 * Math.Cos(elapsed / state.PeriodSeconds * Math.PI * 2.0);
                            state.Visual.Opacity = state.MinOpacity + (state.MaxOpacity - state.MinOpacity) * wave;
                        }

                        for (var i = 0; i < _pendingRemove.Count; i++)
                            _pulses.Remove(_pendingRemove[i]);
                    }

                    // 4. 推进降级流光循环
                    if (_flows.Count > 0)
                    {
                        _pendingRemove.Clear();
                        foreach (var pair in _flows)
                        {
                            var state = pair.Value;
                            if (!hostVisible || !state.Visual.IsEffectivelyVisible || !state.Visual.IsAttachedToVisualTree())
                            {
                                _pendingRemove.Add(pair.Key);
                                continue;
                            }

                            // 布局完成后立即无缝升级至 CompositionVisual 合成线程动画并退出 UI 线程循环
                            if (CompositorLoopRegistry.TryStartFlow(state.Visual, state.CycleDistance, state.PeriodSeconds, state.PhaseOffsetSeconds))
                            {
                                _pendingRemove.Add(pair.Key);
                                continue;
                            }

                            var elapsed = Stopwatch.GetElapsedTime(state.StartTimestamp, now).TotalSeconds + state.PhaseOffsetSeconds;
                            var progress = elapsed / state.PeriodSeconds % 1.0;
                            if (progress < 0.0)
                                progress += 1.0;
                            state.Slot.Translate.X = -state.CycleDistance * (1.0 - progress);
                        }

                        for (var i = 0; i < _pendingRemove.Count; i++)
                            _flows.Remove(_pendingRemove[i]);
                    }

                    if (ActiveCount > 0)
                        RequestFrameIfNeeded();
                }
            }

            private static readonly ConditionalWeakTable<TopLevel, TopLevelDriver> Drivers = new();
            private static readonly ConditionalWeakTable<Visual, TopLevelDriver> VisualToDriver = new();
            private static readonly List<WeakReference<TopLevelDriver>> TrackedDrivers = new(4);

            public static int TotalActiveCount
            {
                get
                {
                    var total = 0;
                    for (var i = TrackedDrivers.Count - 1; i >= 0; i--)
                    {
                        if (TrackedDrivers[i].TryGetTarget(out var driver))
                            total += driver.ActiveCount;
                        else
                            TrackedDrivers.RemoveAt(i);
                    }

                    return total;
                }
            }

            private static TopLevelDriver GetDriver(TopLevel topLevel)
            {
                if (Drivers.TryGetValue(topLevel, out var existing))
                    return existing;

                var created = new TopLevelDriver(topLevel);
                Drivers.Add(topLevel, created);
                TrackedDrivers.Add(new WeakReference<TopLevelDriver>(created));
                return created;
            }

            public static void StartTween(Visual visual, TopLevel topLevel, ActiveVisualTween tween)
            {
                if (VisualToDriver.TryGetValue(visual, out var oldDriver))
                    oldDriver.RemoveTween(visual);

                var driver = GetDriver(topLevel);
                VisualToDriver.AddOrUpdate(visual, driver);
                driver.SetTween(visual, tween);
            }

            public static void CancelTween(Visual visual)
            {
                if (VisualToDriver.TryGetValue(visual, out var driver))
                    driver.RemoveTween(visual);
            }

            public static void StartSpin(Visual visual, TopLevel topLevel, double dps)
            {
                if (VisualToDriver.TryGetValue(visual, out var oldDriver))
                    oldDriver.RemoveSpin(visual);

                var driver = GetDriver(topLevel);
                VisualToDriver.AddOrUpdate(visual, driver);
                driver.SetSpin(visual, dps);
            }

            public static void StopSpin(Visual visual, bool immediate)
            {
                var wasActive = VisualToDriver.TryGetValue(visual, out var driver) && driver.RemoveSpin(visual);
                if (!TryGetTransformSlot(visual, out var slot))
                    return;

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

            public static void StartPulse(Visual visual, TopLevel topLevel, double minOpacity, double maxOpacity, double periodSeconds)
            {
                if (VisualToDriver.TryGetValue(visual, out var oldDriver))
                    oldDriver.RemovePulse(visual);

                var driver = GetDriver(topLevel);
                VisualToDriver.AddOrUpdate(visual, driver);
                driver.SetPulse(visual, minOpacity, maxOpacity, periodSeconds);
            }

            public static void StopPulse(Visual visual, double restoreOpacity, bool immediate)
            {
                var wasActive = VisualToDriver.TryGetValue(visual, out var driver) && driver.RemovePulse(visual);
                if (immediate || !IsVisualHostVisible(visual))
                {
                    CancelTween(visual);
                    visual.Opacity = restoreOpacity;
                    return;
                }

                if (wasActive || Math.Abs(visual.Opacity - restoreOpacity) > 0.005)
                    AnimateTo(visual, targetOpacity: restoreOpacity, duration: MicroDuration, easing: ModernEasingKind.MicroEase);
            }

            public static void StartFlow(Visual visual, TopLevel topLevel, double distance, double period, double phaseOffset)
            {
                if (VisualToDriver.TryGetValue(visual, out var oldDriver))
                    oldDriver.RemoveFlow(visual);

                var driver = GetDriver(topLevel);
                VisualToDriver.AddOrUpdate(visual, driver);
                driver.SetFlow(visual, Math.Max(0.0, distance), Math.Max(0.2, period), phaseOffset);
            }

            public static void StopFlow(Visual visual)
            {
                if (VisualToDriver.TryGetValue(visual, out var driver))
                    driver.RemoveFlow(visual);

                if (TryGetTransformSlot(visual, out var slot))
                {
                    slot.Translate.X = 0.0;
                    slot.Translate.Y = 0.0;
                }
            }
        }
    }
}
