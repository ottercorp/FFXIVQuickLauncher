#nullable enable

using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using XIVLauncher.Avalonia.Controls;
using XIVLauncher.Avalonia.Motion;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views.Modern
{
    /// <summary>
    /// 现代模式登录前/登录中独立阶段视图（承载左下角 Logo、右侧毛玻璃登录栏与 5 卡片语义方向轮播）。
    /// </summary>
    public partial class ModernLoginStageView : UserControl
    {
        public event EventHandler<Control>? AccountSwitcherRequested;

        public FrostedGlassPanel SidebarGlass => LoginSidebarGlass;
        public Control SidebarHost => LoginSidebarHost;
        public Control ContentPanel => LoginContentPanel;
        public Control AccountSwitcherAnchor => LoginAccountSwitcherButton;

        public ModernLoginStageView()
        {
            InitializeComponent();
        }

        /// <summary>
        /// 控制登录加载环形指示器启停。
        /// </summary>
        public void SetLoginSpinnerActive(bool active)
        {
            LoginProgressSpinner.IsActive = active;
        }

        /// <summary>
        /// 按语义方向切换登录侧栏内部卡片（主表单 -> 登录中/扫码/注入/验证码 属于前进，回到主表单属于返回）。
        /// </summary>
        public void SyncLoginCardIndex(int targetIndex, bool animate)
        {
            var currentIndex = ModernLoginCardCarousel.SelectedIndex;
            if (currentIndex == targetIndex)
                return;

            if (ModernLoginCardCarousel.PageTransition is ModernDirectionalTransition transition)
            {
                if (animate)
                {
                    const int mainPageIndex = (int)MainWindowViewModel.LoginCard.MainPage;
                    if (currentIndex == mainPageIndex && targetIndex != mainPageIndex)
                        transition.NextForwardOverride = true;
                    else if (currentIndex != mainPageIndex && targetIndex == mainPageIndex)
                        transition.NextForwardOverride = false;
                    else
                        transition.NextForwardOverride = targetIndex > currentIndex;
                }
                else
                {
                    transition.NextForwardOverride = null;
                }
            }

            ModernLoginCardCarousel.SelectedIndex = targetIndex;
        }

        private void AccountSwitcherButton_OnClick(object? sender, RoutedEventArgs e)
        {
            AccountSwitcherRequested?.Invoke(this, LoginAccountSwitcherButton);
        }
    }
}
