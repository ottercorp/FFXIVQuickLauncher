#nullable enable

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using XIVLauncher.Accounts;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    public partial class AccountSwitcherWindow : Window
    {
        private const double DragThreshold = 6.0;
        private static readonly DataFormat<string> DragDataFormat =
            DataFormat.CreateStringApplicationFormat("XIVLauncher.AccountSwitcherEntry");

        private Point _dragStartPoint;
        private ListBoxItem? _draggedItem;
        private PointerPressedEventArgs? _dragTriggerEvent;
        private int _draggedIndex = -1;
        private bool _isDragging;
        private bool _closing;

        public event EventHandler<XivAccount>? OnAccountSwitchedEventHandler;
        public event EventHandler<XivAccount>? AccountSwitched;
        public event EventHandler<XivAccount>? AccountRemoved;

        public AccountSwitcherViewModel? ViewModel => DataContext as AccountSwitcherViewModel;

        public AccountSwitcherWindow()
        {
            InitializeComponent();
            WireListBoxEvents();
        }

        public AccountSwitcherWindow(AccountManager manager)
            : this()
        {
            var viewModel = new AccountSwitcherViewModel(manager);
            viewModel.AccountSwitched += (_, account) =>
            {
                OnAccountSwitchedEventHandler?.Invoke(this, account);
                AccountSwitched?.Invoke(this, account);
            };
            viewModel.AccountRemoved += (_, account) =>
            {
                AccountRemoved?.Invoke(this, account);
            };
            viewModel.RequestClose += (_, _) =>
            {
                CloseGracefully(reactivateOwner: true);
            };

            DataContext = viewModel;
        }

        private void WireListBoxEvents()
        {
            AccountListBox.AddHandler(PointerPressedEvent, AccountListBox_OnPointerPressed, RoutingStrategies.Tunnel);
            AccountListBox.AddHandler(PointerMovedEvent, AccountListBox_OnPointerMoved, RoutingStrategies.Tunnel);
            AccountListBox.AddHandler(PointerReleasedEvent, AccountListBox_OnPointerReleased, RoutingStrategies.Bubble);
            AccountListBox.AddHandler(DragDrop.DragOverEvent, AccountListBox_OnDragOver);
            AccountListBox.AddHandler(DragDrop.DropEvent, AccountListBox_OnDrop);
        }

        private void AccountSwitcher_OnDeactivated(object? sender, EventArgs e)
        {
            // 延迟到当前 Win32 WM_ACTIVATE 焦点切换完成后再销毁窗口，
            // 避免在激活主窗口中途同步触发 DestroyWindow 导致系统将焦点错误回退到背后的其他应用。
            CloseGracefully(reactivateOwner: false);
        }

        private void CloseGracefully(bool reactivateOwner)
        {
            if (_closing)
                return;

            _closing = true;
            Dispatcher.UIThread.Post(() =>
            {
                if (reactivateOwner && Owner is Window ownerWindow && ownerWindow.IsVisible)
                {
                    ownerWindow.Activate();
                }

                Close();
            }, DispatcherPriority.Input);
        }

        private void AccountListBox_OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            var item = FindAncestorListBoxItem(e.Source as Visual);
            if (item == null)
                return;

            var props = e.GetCurrentPoint(AccountListBox).Properties;
            if (props.IsRightButtonPressed)
            {
                item.IsSelected = true;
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

            var item = FindAncestorListBoxItem(e.Source as Visual);
            if (item?.DataContext is not AccountSwitcherEntry entry)
                return;

            ViewModel?.SelectAccountCommand.Execute(entry);
        }

        private void AccountListBox_OnDragOver(object? sender, DragEventArgs e)
        {
            if (e.DataTransfer.Contains(DragDataFormat))
            {
                e.DragEffects = DragDropEffects.Move;
            }
            else
            {
                e.DragEffects = DragDropEffects.None;
            }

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

        private static ListBoxItem? FindAncestorListBoxItem(Visual? visual)
        {
            return visual?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        }
    }
}
