#nullable enable

using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.VisualTree;
using Material.Icons;
using Material.Icons.Avalonia;
using XIVLauncher.Avalonia.Behaviors;
using XIVLauncher.Avalonia.Services;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views.Modern.Dialogs
{
    /// <summary>
    /// 现代模式统一消息弹窗内容视图：
    /// 同时服务于主窗口内嵌毛玻璃模态浮层与独立降级弹窗，确保两处视觉、语义徽标、按钮排版与交互完全一致。
    /// </summary>
    public partial class ModernMessageDialogView : UserControl
    {
        private CustomMessageBoxViewModel? _boundViewModel;

        public event EventHandler? CloseRequested;

        public ModernMessageDialogView()
        {
            InitializeComponent();
        }

        public string ResolvedTitle { get; private set; } = "提示";

        /// <summary>
        /// 仅在独立顶层窗口承载时开启顶部拖拽区域，避免内嵌模态浮层误拖主窗口。
        /// </summary>
        public void EnableStandaloneWindowDrag()
        {
            WindowDragStrip.IsVisible = true;
            WindowDragBehavior.SetEnableDrag(WindowDragStrip, true);
        }

        public void BindViewModel(CustomMessageBoxViewModel viewModel)
        {
            if (viewModel == null)
                throw new ArgumentNullException(nameof(viewModel));

            UnbindViewModel();

            _boundViewModel = viewModel;
            DataContext = viewModel;
            _boundViewModel.PropertyChanged += OnViewModelPropertyChanged;

            ResolvedTitle = ModernWindowTheme.ResolveDialogTitle(viewModel);
            DialogTitleText.Text = ResolvedTitle;
            DialogSurfaceRoot.MaxWidth = viewModel.HasDescription ? 580 : 520;

            ApplyToneVisual(ModernWindowTheme.ResolveDialogTone(viewModel));
            SyncButtonLabels();
            SyncAuxiliaryFooter();
        }

        public void UnbindViewModel()
        {
            if (MessageContextPopup.IsOpen)
                MessageContextPopup.IsOpen = false;

            if (_boundViewModel != null)
            {
                _boundViewModel.PropertyChanged -= OnViewModelPropertyChanged;
                _boundViewModel = null;
            }
        }

        /// <summary>
        /// 将键盘焦点落到当前默认按钮，支持打开后直接按回车确认。
        /// </summary>
        public void FocusDefaultButton()
        {
            if (_boundViewModel == null)
                return;

            if (_boundViewModel.IsButton1Default && _boundViewModel.IsButton1Visible && _boundViewModel.IsButton1Enabled)
                Button1.Focus();
            else if (_boundViewModel.IsButton2Default && _boundViewModel.IsButton2Visible)
                Button2.Focus();
            else if (_boundViewModel.IsButton3Default && _boundViewModel.IsButton3Visible)
                Button3.Focus();
            else if (_boundViewModel.IsButton1Visible && _boundViewModel.IsButton1Enabled)
                Button1.Focus();
        }

        /// <summary>
        /// 处理内嵌模态时的回车确认与 Ctrl+C 复制快捷操作。
        /// </summary>
        public bool HandleShortcutKey(KeyEventArgs e)
        {
            if (_boundViewModel == null)
                return false;

            if (e.Key == Key.C && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                // 若用户已在详情文本框中选字，交给文本框原生复制，不拦截
                if (DescriptionTextBox.IsFocused && !string.IsNullOrEmpty(DescriptionTextBox.SelectedText))
                    return false;

                if (_boundViewModel.CopyMessageTextCommand.CanExecute(null))
                {
                    _boundViewModel.CopyMessageTextCommand.Execute(null);
                    return true;
                }
            }

            if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
            {
                // 若当前焦点已落在弹窗内的其他按钮上（例如用户按 Tab 切换到“否/取消”或辅助链接），
                // 交由该按钮原生处理回车，避免强制触发默认按钮造成误操作
                if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Button focusedButton
                    && focusedButton.IsEffectivelyEnabled
                    && focusedButton.IsEffectivelyVisible
                    && this.IsVisualAncestorOf(focusedButton))
                {
                    return false;
                }

                if (_boundViewModel.IsButton1Default && _boundViewModel.IsButton1Visible && _boundViewModel.IsButton1Enabled)
                {
                    _boundViewModel.Button1Command.Execute(null);
                    return true;
                }

                if (_boundViewModel.IsButton2Default && _boundViewModel.IsButton2Visible)
                {
                    _boundViewModel.Button2Command.Execute(null);
                    return true;
                }

                if (_boundViewModel.IsButton3Default && _boundViewModel.IsButton3Visible)
                {
                    _boundViewModel.Button3Command.Execute(null);
                    return true;
                }
            }

            return false;
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(CustomMessageBoxViewModel.Button1Text)
                or nameof(CustomMessageBoxViewModel.Button2Text)
                or nameof(CustomMessageBoxViewModel.Button3Text))
            {
                SyncButtonLabels();
            }
            else if (e.PropertyName is nameof(CustomMessageBoxViewModel.ShowHelpLinks)
                     or nameof(CustomMessageBoxViewModel.ShowDiscordLink)
                     or nameof(CustomMessageBoxViewModel.ShowReportLinks)
                     or nameof(CustomMessageBoxViewModel.ShowOfficialLauncher)
                     or nameof(CustomMessageBoxViewModel.ShowNewGitHubIssue)
                     or nameof(CustomMessageBoxViewModel.ShowPackTroubleshooting))
            {
                SyncAuxiliaryFooter();
            }
        }

        private void ApplyToneVisual(ModernDialogTone tone)
        {
            if (tone == ModernDialogTone.None)
            {
                ToneIcon.IsVisible = false;
                return;
            }

            ToneIcon.IsVisible = true;

            var (iconKind, fgKey) = tone switch
            {
                ModernDialogTone.Success => (
                    MaterialIconKind.CheckCircleOutline,
                    "ModernDialogSuccessFgBrush"),
                ModernDialogTone.Warning => (
                    MaterialIconKind.AlertOutline,
                    "ModernDialogWarningFgBrush"),
                ModernDialogTone.Error => (
                    MaterialIconKind.AlertCircleOutline,
                    "ModernDialogErrorFgBrush"),
                ModernDialogTone.Question => (
                    MaterialIconKind.HelpCircleOutline,
                    "ModernDialogInfoFgBrush"),
                _ => (
                    MaterialIconKind.InformationOutline,
                    "ModernDialogInfoFgBrush"),
            };

            ToneIcon.Kind = iconKind;
            ToneIcon[!MaterialIcon.ForegroundProperty] = new DynamicResourceExtension(fgKey);
        }

        private void SyncButtonLabels()
        {
            if (_boundViewModel == null)
                return;

            Button1.Content = ModernWindowTheme.CleanButtonLabel(_boundViewModel.Button1Text);
            Button2.Content = ModernWindowTheme.CleanButtonLabel(_boundViewModel.Button2Text);
            Button3.Content = ModernWindowTheme.CleanButtonLabel(_boundViewModel.Button3Text);

            var copyLabel = ModernWindowTheme.CleanButtonLabel(_boundViewModel.CopyWithShortcutLoc);
            CopyMenuItemLabel.Text = string.IsNullOrEmpty(copyLabel) ? "复制" : copyLabel;
        }

        private void SyncAuxiliaryFooter()
        {
            if (_boundViewModel == null)
                return;

            var showPack = ModernWindowTheme.ShouldShowTroubleshootingAction(_boundViewModel);
            PackTroubleshootingButton.IsVisible = showPack;

            var hasAuxiliaryLinks = _boundViewModel.ShowOfficialLauncher
                || _boundViewModel.ShowDiscordLink
                || _boundViewModel.ShowHelpLinks
                || _boundViewModel.ShowReportLinks
                || _boundViewModel.ShowNewGitHubIssue
                || showPack;

            AuxiliaryLinksPanel.IsVisible = hasAuxiliaryLinks;
            FooterDivider.IsVisible = hasAuxiliaryLinks;
            FooterActionsGrid.Margin = hasAuxiliaryLinks
                ? new Thickness(0)
                : new Thickness(0, 22, 0, 0);
        }

        private void CloseButton_OnClick(object? sender, RoutedEventArgs e)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        private void MessageContentGrid_OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(MessageContentGrid).Properties.IsRightButtonPressed)
                return;

            if (MessageContextPopup.IsOpen)
                MessageContextPopup.IsOpen = false;

            MessageContextPopup.IsOpen = true;
            e.Handled = true;
        }

        private void CopyMessageMenuItem_OnClick(object? sender, RoutedEventArgs e)
        {
            MessageContextPopup.IsOpen = false;
            if (_boundViewModel?.CopyMessageTextCommand.CanExecute(null) == true)
                _boundViewModel.CopyMessageTextCommand.Execute(null);
        }
    }
}
