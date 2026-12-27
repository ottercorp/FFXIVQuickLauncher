#nullable enable

using System;
using Avalonia.Controls;
using Avalonia.Input;
using XIVLauncher.Avalonia.Services;
using XIVLauncher.Services;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views.Modern.Dialogs
{
    /// <summary>
    /// 现代模式独立消息对话框（主窗口未显示、已最小化或启动阶段使用）：
    /// 复用与内嵌毛玻璃模态浮层完全相同的 ModernMessageDialogView 内容视图。
    /// </summary>
    public partial class ModernMessageBoxWindow : Window
    {
        private readonly CustomMessageBoxViewModel _viewModel;

        public CustomMessageBoxViewModel ViewModel => _viewModel;

        public ModernMessageBoxWindow()
            : this(new CustomMessageBoxViewModel())
        {
        }

        public ModernMessageBoxWindow(CustomMessageBoxViewModel viewModel)
        {
            _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));

            InitializeComponent();
            ModernWindowTheme.Apply(this);

            DataContext = _viewModel;
            DialogContent.EnableStandaloneWindowDrag();
            DialogContent.BindViewModel(_viewModel);
            Title = DialogContent.ResolvedTitle;
            _viewModel.RequestClose += OnViewModelRequestClose;
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);

            AppServices.Platform.PlaySystemSound(_viewModel.Icon);
            ModernWindowTheme.PlayEntranceMotion(DialogCardRoot);
            DialogContent.FocusDefaultButton();
        }

        private void OnViewModelRequestClose(object? sender, EventArgs e)
        {
            Close(_viewModel.Result);
        }

        private void DialogContent_OnCloseRequested(object? sender, EventArgs e)
        {
            Close(_viewModel.Result);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close(_viewModel.Result);
                e.Handled = true;
                return;
            }

            if (DialogContent.HandleShortcutKey(e))
            {
                e.Handled = true;
                return;
            }

            base.OnKeyDown(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            _viewModel.RequestClose -= OnViewModelRequestClose;
            DialogContent.UnbindViewModel();
            _viewModel.Dispose();
            base.OnClosed(e);
        }
    }
}
