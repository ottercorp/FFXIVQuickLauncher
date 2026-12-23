#nullable enable

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using XIVLauncher.Avalonia.Controls;
using XIVLauncher.Avalonia.Motion;
using XIVLauncher.Settings;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views.Modern
{
    /// <summary>
    /// 现代模式主页可停靠毛玻璃公告组件（支持单行轮播、多行虚拟化新闻列表展开及 4 角停靠）。
    /// </summary>
    public partial class ModernNoticeWidgetView : UserControl
    {
        private string _lastNoticeTitle = string.Empty;
        private bool _isNoticeListExpanded;
        private bool _isUpdatingNoticeMenuState;
        private ModernNoticePosition _noticePosition = ModernNoticePosition.TopLeft;

        private MainWindowViewModel? Model => DataContext as MainWindowViewModel;

        public FrostedGlassPanel BarGlass => NoticeBarGlass;
        public FrostedGlassPanel ListGlass => NoticeListGlass;
        public FrostedGlassPanel ExpandGlass => NoticeExpandGlass;
        public FrostedGlassPanel MenuGlass => NoticeMenuGlass;

        public ModernNoticeWidgetView()
        {
            InitializeComponent();
        }

        public void SetInitialNoticeTitle(string title)
        {
            _lastNoticeTitle = title;
            NoticeCurrentText.Text = title;
            ModernMotion.ResetVisualState(NoticeCurrentPage, opacity: 1.0);
            NoticeOutgoingPage.IsVisible = false;
        }

        public void TransitionNoticePage(string nextTitle, int direction, bool hostVisible)
        {
            var previous = _lastNoticeTitle;
            _lastNoticeTitle = nextTitle;

            if (string.Equals(previous, nextTitle, StringComparison.Ordinal)
                || !hostVisible
                || !ModernMotion.IsVisualHostVisible(this)
                || string.IsNullOrEmpty(previous))
            {
                NoticeCurrentText.Text = nextTitle;
                ModernMotion.ResetVisualState(NoticeCurrentPage, opacity: 1.0);
                NoticeOutgoingPage.IsVisible = false;
                return;
            }

            var pageWidth = NoticeSlideViewport.Bounds.Width > 1.0 ? NoticeSlideViewport.Bounds.Width : 340.0;
            var slideFromX = direction >= 0 ? pageWidth : -pageWidth;

            if (ModernMotion.IsReducedMotion)
            {
                NoticeOutgoingText.Text = previous;
                NoticeOutgoingPage.IsVisible = true;
                ModernMotion.ResetVisualState(NoticeOutgoingPage, opacity: 1.0);
                ModernMotion.AnimateTo(
                    NoticeOutgoingPage,
                    targetOpacity: 0.0,
                    duration: ModernMotion.ReducedFadeDuration,
                    easing: ModernEasingKind.MicroEase,
                    onCompleted: () => NoticeOutgoingPage.IsVisible = false);

                NoticeCurrentText.Text = nextTitle;
                ModernMotion.ResetVisualState(NoticeCurrentPage, opacity: 0.0);
                ModernMotion.AnimateTo(
                    NoticeCurrentPage,
                    targetOpacity: 1.0,
                    duration: ModernMotion.ReducedFadeDuration,
                    easing: ModernEasingKind.MicroEase);
                return;
            }

            NoticeOutgoingText.Text = previous;
            NoticeOutgoingPage.IsVisible = true;
            var outSlot = ModernMotion.EnsureTransformSlot(NoticeOutgoingPage);
            ModernMotion.CancelVisualAnimations(NoticeOutgoingPage);
            outSlot.Translate.X = 0.0;
            outSlot.Translate.Y = 0.0;
            NoticeOutgoingPage.Opacity = 1.0;

            ModernMotion.AnimateTo(
                NoticeOutgoingPage,
                targetOpacity: 1.0,
                targetTranslateX: -slideFromX,
                duration: ModernMotion.StageDuration,
                easing: ModernEasingKind.AppleStandard,
                onCompleted: () =>
                {
                    NoticeOutgoingPage.IsVisible = false;
                    outSlot.Translate.X = 0.0;
                });

            NoticeCurrentText.Text = nextTitle;
            var inSlot = ModernMotion.EnsureTransformSlot(NoticeCurrentPage);
            ModernMotion.CancelVisualAnimations(NoticeCurrentPage);
            inSlot.Translate.X = slideFromX;
            inSlot.Translate.Y = 0.0;
            NoticeCurrentPage.Opacity = 1.0;

            ModernMotion.AnimateTo(
                NoticeCurrentPage,
                targetOpacity: 1.0,
                targetTranslateX: 0.0,
                duration: ModernMotion.StageDuration,
                easing: ModernEasingKind.AppleStandard);
        }

        public void ApplyNoticePosition(ModernNoticePosition position)
        {
            if (!Enum.IsDefined(position))
                position = ModernNoticePosition.TopLeft;

            _noticePosition = position;
            var rightSide = position is ModernNoticePosition.TopRight or ModernNoticePosition.BottomRight;
            var bottomSide = position is ModernNoticePosition.BottomLeft or ModernNoticePosition.BottomRight;

            // 左侧停靠时菜单按钮在右侧；右侧停靠时菜单按钮换到左侧
            var currentIndex = NoticeBarHost.Children.IndexOf(NoticeExpandButtonHost);
            var targetIndex = rightSide ? 0 : NoticeBarHost.Children.Count - 1;
            if (currentIndex != targetIndex)
            {
                NoticeBarHost.Children.Remove(NoticeExpandButtonHost);
                if (rightSide)
                    NoticeBarHost.Children.Insert(0, NoticeExpandButtonHost);
                else
                    NoticeBarHost.Children.Add(NoticeExpandButtonHost);
            }

            NoticeBarHost.HorizontalAlignment = rightSide ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            NoticeBarHost.VerticalAlignment = bottomSide ? VerticalAlignment.Bottom : VerticalAlignment.Top;
            NoticeBarHost.Margin = position switch
            {
                ModernNoticePosition.TopLeft => new Thickness(32, 12, 0, 0),
                ModernNoticePosition.TopRight => new Thickness(0, 12, 32, 0),
                ModernNoticePosition.BottomLeft => new Thickness(32, 0, 0, 124),
                ModernNoticePosition.BottomRight => new Thickness(0, 0, 32, 174),
                _ => new Thickness(32, 0, 0, 124),
            };

            UpdateNoticeMenuFlyoutPlacement();
            UpdateNoticeMenuState();
        }

        public void SetNoticeListExpanded(bool expanded, bool animate, bool persist = false)
        {
            if (_isNoticeListExpanded == expanded)
                return;

            _isNoticeListExpanded = expanded;
            if (persist)
                Model?.SaveModernNoticeListExpanded(expanded);

            UpdateNoticeMenuState();

            if (!animate || !ModernMotion.IsVisualHostVisible(this))
            {
                SnapPanelVisibility(NoticeBarCard, !expanded);
                SnapPanelVisibility(NoticeListCard, expanded);
            }
            else if (expanded)
            {
                ModernMotion.HideSurface(NoticeBarCard, toTranslateX: 0, toTranslateY: 0, toScale: 1.0, duration: ModernMotion.SurfaceExitDuration);
                ModernMotion.ShowSurface(NoticeListCard, fromTranslateX: 0, fromTranslateY: -4, fromScale: 1.0, duration: ModernMotion.SurfaceEnterDuration);
            }
            else
            {
                ModernMotion.HideSurface(NoticeListCard, toTranslateX: 0, toTranslateY: -4, toScale: 1.0, duration: ModernMotion.SurfaceExitDuration);
                ModernMotion.ShowSurface(NoticeBarCard, fromTranslateX: 0, fromTranslateY: 0, fromScale: 1.0, duration: ModernMotion.SurfaceEnterDuration);
            }

            if (expanded && NoticeListBox.Scroll is ScrollViewer noticeScroll)
                noticeScroll.Offset = default;
        }

        private void NoticeMenuFlyout_OnOpened(object? sender, EventArgs e)
        {
            if (!ReferenceEquals(NoticeMenuCard.DataContext, DataContext))
                NoticeMenuCard.DataContext = DataContext;

            UpdateNoticeMenuFlyoutPlacement();
            UpdateNoticeMenuState();
            NoticeExpandButtonHost.Classes.Set("modern-notice-menu-open", true);
            Dispatcher.UIThread.Post(() => NoticeMenuGlass.InvalidateIfGeometryChanged(), DispatcherPriority.Render);
        }

        private void NoticeMenuFlyout_OnClosed(object? sender, EventArgs e)
        {
            NoticeExpandButtonHost.Classes.Set("modern-notice-menu-open", false);
        }

        private void NoticeMultiLineToggle_OnClick(object? sender, RoutedEventArgs e)
        {
            if (_isUpdatingNoticeMenuState)
                return;

            SetNoticeListExpanded(NoticeMultiLineToggle.IsChecked == true, animate: true, persist: true);
        }

        private void NoticePositionComboBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingNoticeMenuState || NoticePositionComboBox.SelectedIndex < 0)
                return;

            var position = (ModernNoticePosition)NoticePositionComboBox.SelectedIndex;
            ApplyNoticePosition(position);
            Model?.SaveModernNoticePosition(position);
        }

        private void NoticeListItem_OnClick(object? sender, RoutedEventArgs e)
        {
            Dispatcher.UIThread.Post(() => SetNoticeListExpanded(false, animate: true, persist: true), DispatcherPriority.Normal);
        }

        private void UpdateNoticeMenuState()
        {
            _isUpdatingNoticeMenuState = true;
            try
            {
                NoticeMultiLineToggle.IsChecked = _isNoticeListExpanded;
                NoticePositionComboBox.SelectedIndex = (int)_noticePosition;
            }
            finally
            {
                _isUpdatingNoticeMenuState = false;
            }
        }

        private void UpdateNoticeMenuFlyoutPlacement()
        {
            if (NoticeExpandButton.Flyout is not Flyout flyout)
                return;

            var rightSide = _noticePosition is ModernNoticePosition.TopRight or ModernNoticePosition.BottomRight;
            var bottomSide = _noticePosition is ModernNoticePosition.BottomLeft or ModernNoticePosition.BottomRight;
            flyout.Placement = (rightSide, bottomSide) switch
            {
                (false, false) => PlacementMode.BottomEdgeAlignedRight,
                (true, false) => PlacementMode.BottomEdgeAlignedLeft,
                (false, true) => PlacementMode.TopEdgeAlignedRight,
                (true, true) => PlacementMode.TopEdgeAlignedLeft,
            };
        }

        private static void SnapPanelVisibility(Visual visual, bool visible)
        {
            ModernMotion.ResetVisualState(visual, opacity: visible ? 1.0 : 0.0);
            visual.IsVisible = visible;
            if (visual is InputElement input)
                input.IsHitTestVisible = visible;
        }
    }
}
