#nullable enable

using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using XIVLauncher.Avalonia.Converters;
using XIVLauncher.Avalonia.Motion;
using XIVLauncher.Common.Util;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views.Modern
{
    /// <summary>
    /// 现代模式主页右下角活动横幅轮播组件（封面+遮罩+标题整页左右滑动，命中降采样缓存零重复解码）。
    /// </summary>
    public partial class ModernBannerCarouselView : UserControl
    {
        private const double FallbackTitleMaxWidth = 196.0;

        private string _lastBannerTitle = string.Empty;
        private Bitmap? _currentBannerBitmap;

        private MainWindowViewModel? Model => DataContext as MainWindowViewModel;

        public ModernBannerCarouselView()
        {
            InitializeComponent();
            BannerSlideViewport.SizeChanged += (_, _) => UpdateCurrentBannerTitleText();
            BannerCurrentTitle.PropertyChanged += (_, e) =>
            {
                if (e.Property == TextBlock.FontFamilyProperty)
                    UpdateCurrentBannerTitleText();
            };
        }

        /// <summary>
        /// 立即落位初始化当前横幅内容（无过渡动画）。
        /// </summary>
        public void SetInitialBanner(byte[]? imageBytes, string title)
        {
            _lastBannerTitle = title;
            _currentBannerBitmap = CachedRawByteArrayToBitmapConverter.DecodeCached(imageBytes, maxDecodeWidth: 540);
            BannerCurrentTitle.Text = FormatBannerTitle(title);
            BannerCurrentImage.Source = _currentBannerBitmap;
            BannerOutgoingPage.IsVisible = false;
            BannerOutgoingImage.Source = null;
            ModernMotion.ResetVisualState(BannerCurrentPage, opacity: 1.0);
        }

        /// <summary>
        /// 整页左右滑动切换到下一张横幅（支持连续点击打断）。
        /// </summary>
        public void TransitionBannerPage(byte[]? nextImageBytes, string nextTitle, int direction, bool hostVisible)
        {
            var nextBitmap = CachedRawByteArrayToBitmapConverter.DecodeCached(nextImageBytes, maxDecodeWidth: 540);
            var previousBitmap = _currentBannerBitmap;
            var previousTitle = _lastBannerTitle;

            var sameContent = ReferenceEquals(previousBitmap, nextBitmap)
                && string.Equals(previousTitle, nextTitle, StringComparison.Ordinal);

            _currentBannerBitmap = nextBitmap;
            _lastBannerTitle = nextTitle;

            BannerCurrentImage.Source = nextBitmap;
            BannerCurrentTitle.Text = FormatBannerTitle(nextTitle);

            if (sameContent
                || (previousBitmap == null && string.IsNullOrEmpty(previousTitle))
                || !hostVisible
                || !ModernMotion.IsVisualHostVisible(this))
            {
                BannerOutgoingPage.IsVisible = false;
                BannerOutgoingImage.Source = null;
                ModernMotion.ResetVisualState(BannerCurrentPage, opacity: 1.0);
                return;
            }

            var pageWidth = BannerSlideViewport.Bounds.Width > 1.0 ? BannerSlideViewport.Bounds.Width : 270.0;
            var slideFromX = direction >= 0 ? pageWidth : -pageWidth;
            var formattedPreviousTitle = FormatBannerTitle(previousTitle);

            if (ModernMotion.IsReducedMotion)
            {
                BannerOutgoingImage.Source = previousBitmap;
                BannerOutgoingTitle.Text = formattedPreviousTitle;
                BannerOutgoingPage.IsVisible = true;
                ModernMotion.ResetVisualState(BannerOutgoingPage, opacity: 1.0);
                ModernMotion.AnimateTo(
                    BannerOutgoingPage,
                    targetOpacity: 0.0,
                    duration: ModernMotion.ReducedFadeDuration,
                    easing: ModernEasingKind.MicroEase,
                    onCompleted: () =>
                    {
                        BannerOutgoingPage.IsVisible = false;
                        BannerOutgoingImage.Source = null;
                    });

                ModernMotion.ResetVisualState(BannerCurrentPage, opacity: 0.0);
                ModernMotion.AnimateTo(
                    BannerCurrentPage,
                    targetOpacity: 1.0,
                    duration: ModernMotion.ReducedFadeDuration,
                    easing: ModernEasingKind.MicroEase);
                return;
            }

            BannerOutgoingImage.Source = previousBitmap;
            BannerOutgoingTitle.Text = formattedPreviousTitle;
            BannerOutgoingPage.IsVisible = true;
            var outSlot = ModernMotion.EnsureTransformSlot(BannerOutgoingPage);
            ModernMotion.CancelVisualAnimations(BannerOutgoingPage);
            outSlot.Translate.X = 0.0;
            outSlot.Translate.Y = 0.0;
            BannerOutgoingPage.Opacity = 1.0;

            ModernMotion.AnimateTo(
                BannerOutgoingPage,
                targetOpacity: 1.0,
                targetTranslateX: -slideFromX,
                duration: ModernMotion.StageDuration,
                easing: ModernEasingKind.AppleStandard,
                onCompleted: () =>
                {
                    BannerOutgoingPage.IsVisible = false;
                    BannerOutgoingImage.Source = null;
                    outSlot.Translate.X = 0.0;
                });

            var inSlot = ModernMotion.EnsureTransformSlot(BannerCurrentPage);
            ModernMotion.CancelVisualAnimations(BannerCurrentPage);
            inSlot.Translate.X = slideFromX;
            inSlot.Translate.Y = 0.0;
            BannerCurrentPage.Opacity = 1.0;

            ModernMotion.AnimateTo(
                BannerCurrentPage,
                targetOpacity: 1.0,
                targetTranslateX: 0.0,
                duration: ModernMotion.StageDuration,
                easing: ModernEasingKind.AppleStandard);
        }

        private void UpdateCurrentBannerTitleText()
        {
            if (!string.IsNullOrEmpty(_lastBannerTitle))
                BannerCurrentTitle.Text = FormatBannerTitle(_lastBannerTitle);
        }

        private string FormatBannerTitle(string? title)
        {
            if (string.IsNullOrWhiteSpace(title))
                return string.Empty;

            var viewportWidth = BannerSlideViewport.Bounds.Width;
            var margin = BannerCurrentTitle.Margin;
            var availableWidth = viewportWidth > margin.Left + margin.Right + 24.0
                ? viewportWidth - margin.Left - margin.Right
                : FallbackTitleMaxWidth;

            var typeface = new Typeface(
                BannerCurrentTitle.FontFamily,
                BannerCurrentTitle.FontStyle,
                BannerCurrentTitle.FontWeight,
                BannerCurrentTitle.FontStretch);
            var fontSize = BannerCurrentTitle.FontSize > 0 ? BannerCurrentTitle.FontSize : 11.5;

            return BannerTitleBalancer.FormatBalancedTwoLines(
                title,
                availableWidth,
                segment => MeasureTextWidth(segment, typeface, fontSize));
        }

        private static double MeasureTextWidth(string text, Typeface typeface, double fontSize)
        {
            var formatted = new FormattedText(
                text,
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                typeface,
                fontSize,
                Brushes.White);
            return formatted.WidthIncludingTrailingWhitespace;
        }

        private void BannerImage_OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(sender as Visual).Properties.IsLeftButtonPressed)
                return;

            if (Model?.News.OpenBannerCommand.CanExecute(null) == true)
            {
                Model.News.OpenBannerCommand.Execute(null);
                e.Handled = true;
            }
        }
    }
}
