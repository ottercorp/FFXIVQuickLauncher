#nullable enable

using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace XIVLauncher.Avalonia.Motion
{
    /// <summary>
    /// 现代登录侧栏专用方向性页面切换过渡：
    /// 进入子流程（登录中/扫码/注入/验证码）向右进入，返回主表单向左退回；
    /// 自动尊重系统“减少动态效果”，切换中途再次操作可直接打断并复位。
    /// </summary>
    public sealed class ModernDirectionalTransition : IPageTransition
    {
        /// <summary>
        /// 方向性水平位移距离（克制，避免夸张大位移引起眩晕）。
        /// </summary>
        public double TravelDistance { get; set; } = 16.0;

        /// <summary>
        /// 外部可按语义覆写一次前进/返回方向（例如主表单 index=1 切到登录中 index=0 在语义上属于“前进”）。
        /// </summary>
        public bool? NextForwardOverride { get; set; }

        public Task Start(Visual? from, Visual? to, bool forward, CancellationToken cancellationToken)
        {
            var effectiveForward = NextForwardOverride ?? forward;
            NextForwardOverride = null;

            if (cancellationToken.IsCancellationRequested)
                return Task.CompletedTask;

            var reduced = ModernMotion.IsReducedMotion;
            var distance = reduced ? 0.0 : TravelDistance;
            var enterFromX = effectiveForward ? distance : -distance;
            var exitToX = effectiveForward ? -distance * 0.6 : distance * 0.6;
            var enterDuration = reduced ? ModernMotion.ReducedFadeDuration : ModernMotion.ContentSwapDuration;
            var exitDuration = reduced ? ModernMotion.ReducedFadeDuration : ModernMotion.MicroDuration;

            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var remaining = 0;
            CancellationTokenRegistration registration = default;

            void OnPieceFinished()
            {
                if (Interlocked.Decrement(ref remaining) == 0)
                {
                    registration.Dispose();
                    tcs.TrySetResult();
                }
            }

            if (from != null)
            {
                remaining++;
                var fromSlot = ModernMotion.EnsureTransformSlot(from);
                ModernMotion.AnimateTo(
                    from,
                    targetOpacity: 0.0,
                    targetTranslateX: exitToX,
                    targetTranslateY: 0.0,
                    targetScale: 1.0,
                    duration: exitDuration,
                    easing: ModernEasingKind.ExitEase,
                    onCompleted: () =>
                    {
                        from.IsVisible = false;
                        from.Opacity = 1.0;
                        fromSlot.Translate.X = 0.0;
                        OnPieceFinished();
                    });
            }

            if (to != null)
            {
                remaining++;
                var toSlot = ModernMotion.EnsureTransformSlot(to);
                to.IsVisible = true;
                to.Opacity = 0.0;
                toSlot.Translate.X = enterFromX;
                toSlot.Translate.Y = 0.0;
                toSlot.Scale.ScaleX = 1.0;
                toSlot.Scale.ScaleY = 1.0;

                ModernMotion.AnimateTo(
                    to,
                    targetOpacity: 1.0,
                    targetTranslateX: 0.0,
                    targetTranslateY: 0.0,
                    targetScale: 1.0,
                    duration: enterDuration,
                    easing: ModernEasingKind.AppleStandard,
                    onCompleted: OnPieceFinished);
            }

            if (remaining == 0)
                return Task.CompletedTask;

            if (cancellationToken.CanBeCanceled)
            {
                registration = cancellationToken.Register(() =>
                {
                    void ResetOnUi()
                    {
                        if (from != null)
                        {
                            ModernMotion.ResetVisualState(from, opacity: 1.0);
                            from.IsVisible = false;
                        }

                        if (to != null)
                        {
                            ModernMotion.ResetVisualState(to, opacity: 1.0);
                            to.IsVisible = true;
                        }
                    }

                    if (Dispatcher.UIThread.CheckAccess())
                        ResetOnUi();
                    else
                        Dispatcher.UIThread.Post(ResetOnUi, DispatcherPriority.Send);

                    registration.Dispose();
                    tcs.TrySetCanceled(cancellationToken);
                });
            }

            return tcs.Task;
        }
    }
}
