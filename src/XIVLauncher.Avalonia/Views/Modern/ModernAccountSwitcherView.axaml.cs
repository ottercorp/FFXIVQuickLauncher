#nullable enable

using System;
using System.Collections.Specialized;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using XIVLauncher.Accounts;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views.Modern
{
    /// <summary>
    /// 现代模式专用账号切换内容视图：
    /// 承载于主视图毛玻璃 Popup 内，复刻“开始游戏”下拉菜单视觉语言，完整保留点击切换、拖拽排序、毛玻璃右键菜单、快捷方式与添加账号能力。
    /// </summary>
    public partial class ModernAccountSwitcherView : UserControl
    {
        private const double DragThreshold = 6.0;
        private static readonly DataFormat<string> DragDataFormat =
            DataFormat.CreateStringApplicationFormat("XIVLauncher.ModernAccountSwitcherEntry");

        private AccountSwitcherViewModel? _boundViewModel;
        private FlyoutBase? _activeRowFlyout;
        private Point _dragStartPoint;
        private ListBoxItem? _draggedItem;
        private PointerPressedEventArgs? _dragTriggerEvent;
        private int _draggedIndex = -1;
        private bool _isDragging;

        public event EventHandler<XivAccount>? AccountSwitched;
        public event EventHandler<XivAccount>? AccountRemoved;
        public event EventHandler<XivAccount>? PasswordPreferenceChanged;
        public event EventHandler? AddAccountRequested;
        public event EventHandler? RequestClose;

        public AccountSwitcherViewModel? ViewModel => DataContext as AccountSwitcherViewModel;

        public ModernAccountSwitcherView()
        {
            InitializeComponent();
            WireListBoxEvents();
        }

        /// <summary>
        /// 绑定账号管理器并刷新已存账号列表、当前已登录高亮及“添加账号”按钮可见性。
        /// </summary>
        public void BindAccountManager(
            AccountManager accountManager,
            string? currentLoggedInAccountId = null,
            bool showAddAccount = false)
        {
            if (accountManager == null)
                throw new ArgumentNullException(nameof(accountManager));

            HideActiveRowFlyout();

            if (_boundViewModel != null)
            {
                _boundViewModel.AccountSwitched -= OnViewModelAccountSwitched;
                _boundViewModel.AccountRemoved -= OnViewModelAccountRemoved;
                _boundViewModel.RequestClose -= OnViewModelRequestClose;
                _boundViewModel.Accounts.CollectionChanged -= OnAccountsCollectionChanged;
            }

            var vm = new AccountSwitcherViewModel(accountManager);
            vm.AccountSwitched += OnViewModelAccountSwitched;
            vm.AccountRemoved += OnViewModelAccountRemoved;
            vm.RequestClose += OnViewModelRequestClose;
            vm.Accounts.CollectionChanged += OnAccountsCollectionChanged;

            if (!string.IsNullOrEmpty(currentLoggedInAccountId))
            {
                vm.SelectedAccount = vm.Accounts.FirstOrDefault(
                    x => string.Equals(x.Account.Id, currentLoggedInAccountId, StringComparison.Ordinal));
            }

            _boundViewModel = vm;
            DataContext = vm;
            AddAccountFooter.IsVisible = showAddAccount;
            UpdateEmptyState();
        }

        public void HideActiveRowFlyout()
        {
            _activeRowFlyout?.Hide();
            _activeRowFlyout = null;
        }

        private void OnViewModelAccountSwitched(object? sender, XivAccount account) =>
            AccountSwitched?.Invoke(this, account);

        private void OnViewModelAccountRemoved(object? sender, XivAccount account)
        {
            UpdateEmptyState();
            AccountRemoved?.Invoke(this, account);
        }

        private void OnViewModelRequestClose(object? sender, EventArgs e) =>
            RequestClose?.Invoke(this, EventArgs.Empty);

        private void OnAccountsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
            UpdateEmptyState();

        private void UpdateEmptyState()
        {
            var hasAccounts = _boundViewModel?.Accounts.Count > 0;
            EmptyStatePanel.IsVisible = !hasAccounts;
            AccountListBox.IsVisible = hasAccounts;
        }

        private void WireListBoxEvents()
        {
            AccountListBox.AddHandler(PointerPressedEvent, AccountListBox_OnPointerPressed, RoutingStrategies.Tunnel);
            AccountListBox.AddHandler(PointerMovedEvent, AccountListBox_OnPointerMoved, RoutingStrategies.Tunnel);
            AccountListBox.AddHandler(PointerReleasedEvent, AccountListBox_OnPointerReleased, RoutingStrategies.Bubble);
            AccountListBox.AddHandler(DragDrop.DragOverEvent, AccountListBox_OnDragOver);
            AccountListBox.AddHandler(DragDrop.DropEvent, AccountListBox_OnDrop);
        }

        private void AddAccountButton_OnClick(object? sender, RoutedEventArgs e)
        {
            HideActiveRowFlyout();
            AddAccountRequested?.Invoke(this, EventArgs.Empty);
        }

        private void AccountMoreButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Button button)
            {
                if (button.DataContext is AccountSwitcherEntry entry && _boundViewModel != null)
                    _boundViewModel.SelectedAccount = entry;

                _activeRowFlyout = button.Flyout;
            }
        }

        private void AccountToggleDontSavePassword_OnClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Control { DataContext: AccountSwitcherEntry entry })
            {
                entry.DontSavePassword = !entry.DontSavePassword;
                PasswordPreferenceChanged?.Invoke(this, entry.Account);
            }

            Dispatcher.UIThread.Post(HideActiveRowFlyout, DispatcherPriority.Normal);
        }

        private void AccountActionMenuItem_OnClick(object? sender, RoutedEventArgs e)
        {
            Dispatcher.UIThread.Post(HideActiveRowFlyout, DispatcherPriority.Normal);
        }

        private void AccountListBox_OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            var sourceVisual = e.Source as Visual;
            var item = FindAncestorListBoxItem(sourceVisual);
            if (item == null)
                return;

            var props = e.GetCurrentPoint(AccountListBox).Properties;
            if (props.IsRightButtonPressed)
            {
                item.IsSelected = true;
                ResetDragState();
                ShowRowActionFlyout(item);
                e.Handled = true;
                return;
            }

            // 点击行内“更多操作”按钮时不进入拖拽或直接切换流程
            if (IsInsideActionButton(sourceVisual))
            {
                item.IsSelected = true;
                ResetDragState();
                return;
            }

            if (!props.IsLeftButtonPressed)
                return;

            _dragStartPoint = e.GetPosition(AccountListBox);
            _draggedItem = item;
            _dragTriggerEvent = e;
            _draggedIndex = AccountListBox.IndexFromContainer(item);
            _isDragging = false;
            item.IsSelected = true;
        }

        private void ShowRowActionFlyout(ListBoxItem item)
        {
            var moreButton = item.GetVisualDescendants()
                .OfType<Button>()
                .FirstOrDefault(b => b.Classes.Contains("modern-account-more-btn"));

            if (moreButton?.Flyout == null)
                return;

            HideActiveRowFlyout();
            _activeRowFlyout = moreButton.Flyout;
            moreButton.Flyout.ShowAt(moreButton);
        }

        private async void AccountListBox_OnPointerMoved(object? sender, PointerEventArgs e)
        {
            if (_draggedItem == null || _isDragging || _draggedIndex < 0 || _dragTriggerEvent == null)
                return;

            var props = e.GetCurrentPoint(AccountListBox).Properties;
            if (!props.IsLeftButtonPressed)
            {
                ResetDragState();
                return;
            }

            var currentPos = e.GetPosition(AccountListBox);
            var delta = currentPos - _dragStartPoint;
            if (Math.Abs(delta.X) < DragThreshold && Math.Abs(delta.Y) < DragThreshold)
                return;

            if (_draggedItem.DataContext is not AccountSwitcherEntry entry)
            {
                ResetDragState();
                return;
            }

            _isDragging = true;

            try
            {
                var data = new DataTransfer();
                data.Add(DataTransferItem.Create(DragDataFormat, entry.Account.Id ?? string.Empty));
                await DragDrop.DoDragDropAsync(_dragTriggerEvent, data, DragDropEffects.Move);
            }
            finally
            {
                ResetDragState();
            }
        }

        private void AccountListBox_OnPointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            var wasDragging = _isDragging;
            ResetDragState();

            if (wasDragging || e.InitialPressMouseButton != MouseButton.Left)
                return;

            var sourceVisual = e.Source as Visual;
            if (IsInsideActionButton(sourceVisual))
                return;

            var item = FindAncestorListBoxItem(sourceVisual);
            if (item?.DataContext is not AccountSwitcherEntry entry)
                return;

            ViewModel?.SelectAccountCommand.Execute(entry);
        }

        private void AccountListBox_OnDragOver(object? sender, DragEventArgs e)
        {
            e.DragEffects = e.DataTransfer.Contains(DragDataFormat)
                ? DragDropEffects.Move
                : DragDropEffects.None;
            e.Handled = true;
        }

        private void AccountListBox_OnDrop(object? sender, DragEventArgs e)
        {
            if (_draggedIndex < 0 || !e.DataTransfer.Contains(DragDataFormat))
                return;

            var targetItem = FindAncestorListBoxItem(e.Source as Visual);
            if (targetItem == null)
                return;

            var targetIndex = AccountListBox.IndexFromContainer(targetItem);
            var oldIndex = _draggedIndex;
            ResetDragState();

            if (targetIndex < 0 || oldIndex < 0 || targetIndex == oldIndex)
                return;

            ViewModel?.MoveAccount(oldIndex, targetIndex);
            e.Handled = true;
        }

        private void ResetDragState()
        {
            _draggedItem = null;
            _dragTriggerEvent = null;
            _draggedIndex = -1;
            _isDragging = false;
        }

        private static bool IsInsideActionButton(Visual? visual) =>
            visual?.FindAncestorOfType<Button>(includeSelf: true) != null;

        private static ListBoxItem? FindAncestorListBoxItem(Visual? visual) =>
            visual?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
    }
}
