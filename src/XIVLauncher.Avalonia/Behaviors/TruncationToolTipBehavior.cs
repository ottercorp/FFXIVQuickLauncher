#nullable enable

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace XIVLauncher.Avalonia.Behaviors
{
    /// <summary>
    /// 仅在目标文本实际发生省略号截断时才显示完整内容 ToolTip，避免文本已完整显示时仍弹出重复提示。
    /// 支持两种用法：
    /// 1. 直接在 <see cref="TextBlock"/> 或其外层容器（如 Button）上设置 <c>ShowWhenTrimmed="True"</c>；
    /// 2. 在外层交互控件上通过 <c>TargetTextBlock="{Binding #SomeTextBlock}"</c> 显式指定监测的文本元素。
    /// </summary>
    public static class TruncationToolTipBehavior
    {
        public static readonly AttachedProperty<bool> ShowWhenTrimmedProperty =
            AvaloniaProperty.RegisterAttached<Control, bool>(
                "ShowWhenTrimmed",
                typeof(TruncationToolTipBehavior));

        public static readonly AttachedProperty<TextBlock?> TargetTextBlockProperty =
            AvaloniaProperty.RegisterAttached<Control, TextBlock?>(
                "TargetTextBlock",
                typeof(TruncationToolTipBehavior));

        static TruncationToolTipBehavior()
        {
            ShowWhenTrimmedProperty.Changed.AddClassHandler<Control>(OnBehaviorPropertyChanged);
            TargetTextBlockProperty.Changed.AddClassHandler<Control>(OnBehaviorPropertyChanged);
        }

        public static bool GetShowWhenTrimmed(Control element) =>
            element.GetValue(ShowWhenTrimmedProperty);

        public static void SetShowWhenTrimmed(Control element, bool value) =>
            element.SetValue(ShowWhenTrimmedProperty, value);

        public static TextBlock? GetTargetTextBlock(Control element) =>
            element.GetValue(TargetTextBlockProperty);

        public static void SetTargetTextBlock(Control element, TextBlock? value) =>
            element.SetValue(TargetTextBlockProperty, value);

        private static void OnBehaviorPropertyChanged(Control control, AvaloniaPropertyChangedEventArgs e)
        {
            control.PointerEntered -= OnPointerEntered;
            control.PointerExited -= OnPointerExited;

            if (GetShowWhenTrimmed(control) || GetTargetTextBlock(control) != null)
            {
                control.PointerEntered += OnPointerEntered;
                control.PointerExited += OnPointerExited;
            }
            else
            {
                ToolTip.SetTip(control, null);
            }
        }

        private static void OnPointerEntered(object? sender, PointerEventArgs e)
        {
            if (sender is not Control control)
                return;

            var target = ResolveTargetTextBlock(control);
            if (target != null && IsTextTrimmed(target))
            {
                ToolTip.SetTip(control, target.Text);
            }
            else
            {
                ToolTip.SetTip(control, null);
            }
        }

        private static void OnPointerExited(object? sender, PointerEventArgs e)
        {
            if (sender is Control control)
                ToolTip.SetTip(control, null);
        }

        private static TextBlock? ResolveTargetTextBlock(Control control)
        {
            if (GetTargetTextBlock(control) is { } explicitTarget)
                return explicitTarget;

            if (control is TextBlock selfTextBlock)
                return selfTextBlock;

            foreach (var descendant in control.GetVisualDescendants())
            {
                if (descendant is TextBlock { IsVisible: true } textBlock
                    && textBlock.TextTrimming != TextTrimming.None)
                {
                    return textBlock;
                }
            }

            return null;
        }

        private static bool IsTextTrimmed(TextBlock textBlock)
        {
            if (string.IsNullOrWhiteSpace(textBlock.Text))
                return false;

            var layout = textBlock.TextLayout;
            if (layout == null)
                return false;

            foreach (var line in layout.TextLines)
            {
                if (line.HasCollapsed)
                    return true;
            }

            return false;
        }
    }
}
