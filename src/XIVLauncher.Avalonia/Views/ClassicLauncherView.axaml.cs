#nullable enable

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using XIVLauncher.Common.Game;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    /// <summary>
    /// 传统模式独立根视图（从 MainWindow 抽离，按需挂载，使现代模式运行时完全不实例化传统视觉树与设置 VM）。
    /// </summary>
    public partial class ClassicLauncherView : UserControl
    {
        private SettingsControl? _settingsControl;

        public event EventHandler<Control>? AccountSwitcherRequested;
        public event EventHandler<bool>? SettingsDismissed;
        public event EventHandler? CloseMainWindowGracefully;

        private MainWindowViewModel? Model => DataContext as MainWindowViewModel;

        public ClassicLauncherView()
        {
            InitializeComponent();
        }

        public void SyncLoginCardIndex()
        {
            if (Model != null && LoginCardCarousel.SelectedIndex != Model.LoginCardTransitionerIndex)
            {
                LoginCardCarousel.SelectedIndex = Model.LoginCardTransitionerIndex;
            }
        }

        public void ReloadSettings()
        {
            _settingsControl?.ReloadSettings();
        }

        public void ShowHomePage()
        {
            MainPageCarousel.SelectedIndex = 0;
        }

        private SettingsControl EnsureSettingsControl()
        {
            if (_settingsControl != null)
                return _settingsControl;

            _settingsControl = new SettingsControl();
            _settingsControl.SettingsDismissed += SettingsControl_OnSettingsDismissed;
            _settingsControl.CloseMainWindowGracefully += SettingsControl_OnCloseMainWindowGracefully;
            ClassicSettingsHost.Content = _settingsControl;
            return _settingsControl;
        }

        private void OpenSettingsButton_OnClick(object? sender, RoutedEventArgs e)
        {
            EnsureSettingsControl().ReloadSettings();
            MainPageCarousel.SelectedIndex = 1;
        }

        private void SwitchToModernUiButton_OnClick(object? sender, RoutedEventArgs e)
        {
            Model?.SwitchToModernUi();
        }

        private void SettingsControl_OnSettingsDismissed(object? sender, EventArgs e)
        {
            MainPageCarousel.SelectedIndex = 0;
            var reloadHeadlines = _settingsControl?.LastSaveChangedHeadlinesSource == true;
            SettingsDismissed?.Invoke(this, reloadHeadlines);
        }

        private void SettingsControl_OnCloseMainWindowGracefully(object? sender, EventArgs e)
        {
            CloseMainWindowGracefully?.Invoke(this, EventArgs.Empty);
        }

        private void AccountSwitcherButton_OnClick(object? sender, RoutedEventArgs e)
        {
            AccountSwitcherRequested?.Invoke(this, AccountSwitcherButton);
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

        private void NewsListBox_OnTapped(object? sender, TappedEventArgs e)
        {
            var itemContainer = FindAncestor<ListBoxItem>(e.Source as Visual);
            if (itemContainer?.DataContext is not News newsItem)
                return;

            if (Model?.News.OpenNewsCommand.CanExecute(newsItem) == true)
            {
                Model.News.OpenNewsCommand.Execute(newsItem);
            }
        }

        private static T? FindAncestor<T>(Visual? current) where T : Visual
        {
            while (current != null)
            {
                if (current is T match)
                    return match;

                current = current.GetVisualParent();
            }

            return null;
        }
    }
}
