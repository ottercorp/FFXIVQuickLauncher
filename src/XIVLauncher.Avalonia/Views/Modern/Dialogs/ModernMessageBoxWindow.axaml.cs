#nullable enable

using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using XIVLauncher.Avalonia.Services;
using XIVLauncher.Services;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views.Modern.Dialogs
{
    /// <summary>
    /// 现代模式专用消息对话框：替代传统 Material 对话框，响应现代深浅主题与强调色。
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
            var resolvedTitle = ModernWindowTheme.ResolveDialogTitle(_viewModel);
            Title = resolvedTitle;
            DialogTitleText.Text = resolvedTitle;
            _viewModel.RequestClose += OnViewModelRequestClose;
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);

            AppServices.Platform.PlaySystemSound(_viewModel.Icon);

            if (_viewModel.IsButton1Default && _viewModel.IsButton1Visible)
                Button1.Focus();
            else if (_viewModel.IsButton2Default && _viewModel.IsButton2Visible)
                Button2.Focus();
            else if (_viewModel.IsButton3Default && _viewModel.IsButton3Visible)
                Button3.Focus();
        }

        private void OnViewModelRequestClose(object? sender, EventArgs e)
        {
            Close(_viewModel.Result);
        }

        private void CloseButton_OnClick(object? sender, RoutedEventArgs e)
        {
            Close(_viewModel.Result);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close(_viewModel.Result);
                e.Handled = true;
            }

            base.OnKeyDown(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            _viewModel.RequestClose -= OnViewModelRequestClose;
            _viewModel.Dispose();
            base.OnClosed(e);
        }
    }
}
