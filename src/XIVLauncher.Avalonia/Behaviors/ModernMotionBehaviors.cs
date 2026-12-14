#nullable enable

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using XIVLauncher.Avalonia.Motion;

namespace XIVLauncher.Avalonia.Behaviors
{
    /// <summary>
    /// 现代模式专用轻量附加动效行为：
    /// 1. FadeInOnImageLoad：异步图片从占位态变为加载完成时柔和淡入，告别生硬弹出；
    /// 2. AnimatePopup：ComboBox / MenuFlyout / ContextMenu 弹出层展开时轻盈落位；
    /// 3. AnimateBadgeReveal：状态徽章（如注入器“已注入”）由隐藏变为显示时轻柔缩放浮现。
    /// </summary>
    public static class ModernMotionBehaviors
    {
        public static readonly AttachedProperty<bool> FadeInOnImageLoadProperty =
            AvaloniaProperty.RegisterAttached<Image, bool>(
                "FadeInOnImageLoad",
                typeof(ModernMotionBehaviors));

        public static readonly AttachedProperty<bool> AnimatePopupProperty =
            AvaloniaProperty.RegisterAttached<Border, bool>(
                "AnimatePopup",
                typeof(ModernMotionBehaviors));

        public static readonly AttachedProperty<bool> AnimateBadgeRevealProperty =
            AvaloniaProperty.RegisterAttached<Control, bool>(
                "AnimateBadgeReveal",
                typeof(ModernMotionBehaviors));

        static ModernMotionBehaviors()
        {
            FadeInOnImageLoadProperty.Changed.AddClassHandler<Image>(OnFadeInOnImageLoadChanged);
            AnimatePopupProperty.Changed.AddClassHandler<Border>(OnAnimatePopupChanged);
            AnimateBadgeRevealProperty.Changed.AddClassHandler<Control>(OnAnimateBadgeRevealChanged);
        }

        public static bool GetFadeInOnImageLoad(Image element) => element.GetValue(FadeInOnImageLoadProperty);
        public static void SetFadeInOnImageLoad(Image element, bool value) => element.SetValue(FadeInOnImageLoadProperty, value);

        public static bool GetAnimatePopup(Border element) => element.GetValue(AnimatePopupProperty);
        public static void SetAnimatePopup(Border element, bool value) => element.SetValue(AnimatePopupProperty, value);

        public static bool GetAnimateBadgeReveal(Control element) => element.GetValue(AnimateBadgeRevealProperty);
        public static void SetAnimateBadgeReveal(Control element, bool value) => element.SetValue(AnimateBadgeRevealProperty, value);

        private static void OnFadeInOnImageLoadChanged(Image image, AvaloniaPropertyChangedEventArgs e)
        {
            image.PropertyChanged -= Image_OnPropertyChanged;
            if (e.GetNewValue<bool>())
            {
                image.PropertyChanged += Image_OnPropertyChanged;
            }
        }

        private static void Image_OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (sender is not Image image || e.Property != Image.SourceProperty)
                return;

            // 仅在图片源从空加载为有效图像、且已挂载到可见树时执行柔化淡入
            if (e.OldValue == null && e.NewValue != null && TopLevel.GetTopLevel(image) != null)
            {
                image.Opacity = 0.0;
                ModernMotion.AnimateTo(
                    image,
                    targetOpacity: 1.0,
                    duration: ModernMotion.ContentSwapDuration,
                    easing: ModernEasingKind.MicroEase);
            }
        }

        private static void OnAnimatePopupChanged(Border border, AvaloniaPropertyChangedEventArgs e)
        {
            border.AttachedToVisualTree -= PopupBorder_OnAttached;
            if (e.GetNewValue<bool>())
            {
                border.AttachedToVisualTree += PopupBorder_OnAttached;
            }
        }

        private static void PopupBorder_OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
        {
            if (sender is not Border border)
                return;

            if (ModernMotion.IsReducedMotion)
            {
                ModernMotion.ResetVisualState(border, opacity: 1.0);
                return;
            }

            // 从触发控件下方轻轻展开（顶部居中缩放原点），传递“由按钮唤出”的因果关系
            var slot = ModernMotion.EnsureTransformSlot(border);
            border.RenderTransformOrigin = new RelativePoint(0.5, 0.0, RelativeUnit.Relative);
            border.Opacity = 0.0;
            slot.Translate.X = 0.0;
            slot.Translate.Y = -4.0;
            slot.Scale.ScaleX = 0.975;
            slot.Scale.ScaleY = 0.975;

            ModernMotion.AnimateTo(
                border,
                targetOpacity: 1.0,
                targetTranslateX: 0.0,
                targetTranslateY: 0.0,
                targetScale: 1.0,
                duration: ModernMotion.MicroDuration,
                easing: ModernEasingKind.AppleStandard);
        }

        private static void OnAnimateBadgeRevealChanged(Control control, AvaloniaPropertyChangedEventArgs e)
        {
            control.PropertyChanged -= Badge_OnPropertyChanged;
            if (e.GetNewValue<bool>())
            {
                control.PropertyChanged += Badge_OnPropertyChanged;
            }
        }

        private static void Badge_OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (sender is not Control control || e.Property != Visual.IsVisibleProperty)
                return;

            if (e.GetNewValue<bool>() && TopLevel.GetTopLevel(control) != null)
            {
                var slot = ModernMotion.EnsureTransformSlot(control);
                control.Opacity = 0.0;
                if (!ModernMotion.IsReducedMotion)
                {
                    slot.Scale.ScaleX = 0.84;
                    slot.Scale.ScaleY = 0.84;
                }

                ModernMotion.AnimateTo(
                    control,
                    targetOpacity: 1.0,
                    targetScale: 1.0,
                    duration: ModernMotion.MicroDuration,
                    easing: ModernEasingKind.AppleStandard);
            }
        }
    }
}
