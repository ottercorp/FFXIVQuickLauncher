#nullable enable

using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using XIVLauncher.Avalonia.Motion;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views.Modern
{
    /// <summary>
    /// 现代模式内置原生服务器状态视图：
    /// 监听 <see cref="WorldStatusViewModel"/> 状态并驱动加载动效、跨块框选文本复制与右键复制菜单。
    /// </summary>
    public partial class ModernWorldStatusView : UserControl
    {
        private readonly WorldStatusSelectionController _selectionController;
        private WorldStatusViewModel? _boundWorldStatusViewModel;

        /// <summary>
        /// 用户点击页内返回按钮时触发，由宿主退回上一页面。
        /// </summary>
        public event EventHandler? CloseRequested;

        public ModernWorldStatusView()
        {
            InitializeComponent();

            _selectionController = new WorldStatusSelectionController(
                ContentScrollViewer,
                ContentSelectionHost,
                OpenTextContextMenu);

            DataContextChanged += OnDataContextChanged;
            AttachedToVisualTree += OnAttachedToVisualTree;
            DetachedFromVisualTree += OnDetachedFromVisualTree;
        }

        /// <summary>
        /// 响应返回操作（标题栏返回按钮、页内返回按钮或 Esc 键）：优先关闭右键菜单，否则退回上一页。
        /// </summary>
        public bool HandleBackNavigation()
        {
            if (TextContextPopup.IsOpen)
            {
                TextContextPopup.IsOpen = false;
                return true;
            }

            CloseRequested?.Invoke(this, EventArgs.Empty);
            return true;
        }

        /// <summary>
        /// 处理服务器状态页内的键盘快捷键（Ctrl+C 复制选中文本、Ctrl+A 全选）。
        /// </summary>
        public bool HandleShortcutKey(KeyEventArgs e)
        {
            if (_boundWorldStatusViewModel?.HasContent != true)
                return false;

            return _selectionController.HandleShortcutKey(e);
        }

        /// <summary>
        /// 清理临时弹层与文本选区（离开页面或卸载时调用）。
        /// </summary>
        public void DismissTransientPopupsImmediate()
        {
            if (TextContextPopup.IsOpen)
                TextContextPopup.IsOpen = false;

            _selectionController.ClearSelection();
        }

        /// <summary>
        /// 重置滚动位置到顶部并清空上次选区（供每次进入视图时调用）。
        /// </summary>
        public void ResetScrollPosition()
        {
            _selectionController.ClearSelection();
            ContentScrollViewer.Offset = new Vector(0, 0);
        }

        /// <summary>
        /// 供宿主窗口在最小化/恢复或减弱动态效果切换时同步内部循环动效。
        /// </summary>
        internal void SyncAnimations()
        {
            SyncLoadingAnimations();
        }

        private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            SyncLoadingAnimations();
        }

        private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            if (TextContextPopup.IsOpen)
                TextContextPopup.IsOpen = false;

            _selectionController.ClearSelection();
            ModernMotion.SetSpinning(RefreshIcon, isSpinning: false, immediate: true);
            InitialLoadingSpinner.IsActive = false;
        }

        private void OnDataContextChanged(object? sender, EventArgs e)
        {
            if (_boundWorldStatusViewModel != null)
                _boundWorldStatusViewModel.PropertyChanged -= OnWorldStatusPropertyChanged;

            _boundWorldStatusViewModel = (DataContext as MainWindowViewModel)?.WorldStatus;

            if (_boundWorldStatusViewModel != null)
                _boundWorldStatusViewModel.PropertyChanged += OnWorldStatusPropertyChanged;

            SyncLoadingAnimations();
        }

        private void OnWorldStatusPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(WorldStatusViewModel.IsLoading)
                or nameof(WorldStatusViewModel.IsInitialLoading)
                or nameof(WorldStatusViewModel.HasContent))
            {
                SyncLoadingAnimations();
            }
        }

        private void SyncLoadingAnimations()
        {
            var canAnimate = IsVisible && !ModernMotion.IsReducedMotion && ModernMotion.IsVisualHostVisible(this);
            var isLoading = _boundWorldStatusViewModel?.IsLoading == true;
            var isInitialLoading = _boundWorldStatusViewModel?.IsInitialLoading == true;

            ModernMotion.SetSpinning(RefreshIcon, isLoading && canAnimate, degreesPerSecond: 380.0, immediate: !canAnimate);
            InitialLoadingSpinner.IsActive = isInitialLoading && canAnimate;
        }

        private void OpenTextContextMenu()
        {
            ContextCopyButton.IsEnabled = _selectionController.HasSelection;
            if (TextContextPopup.IsOpen)
                TextContextPopup.IsOpen = false;

            TextContextPopup.IsOpen = true;
        }

        private void TextContextPopup_OnOpened(object? sender, EventArgs e)
        {
            Dispatcher.UIThread.Post(() => TextContextGlass.InvalidateIfGeometryChanged(), DispatcherPriority.Render);
        }

        private void ContextCopyButton_OnClick(object? sender, RoutedEventArgs e)
        {
            TextContextPopup.IsOpen = false;
            _selectionController.CopySelection();
        }

        private void ContextSelectAllButton_OnClick(object? sender, RoutedEventArgs e)
        {
            TextContextPopup.IsOpen = false;
            _selectionController.SelectAll();
        }

        private void BackButton_OnClick(object? sender, RoutedEventArgs e)
        {
            HandleBackNavigation();
        }
    }
}
