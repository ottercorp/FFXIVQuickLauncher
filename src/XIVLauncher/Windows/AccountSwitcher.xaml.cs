using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using XIVLauncher.Accounts;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Windows
{
    /// <summary>
    /// Interaction logic for AccountSwitcher.xaml
    /// </summary>
    public partial class AccountSwitcher : Window
    {
        private Point startPoint;
        private ListViewItem draggedItem;
        private bool _closing;

        public EventHandler<XivAccount> OnAccountSwitchedEventHandler;

        public AccountSwitcherViewModel ViewModel { get; }

        public AccountSwitcher(AccountManager accountManager)
        {
            InitializeComponent();

            ViewModel = new AccountSwitcherViewModel(accountManager);
            ViewModel.AccountSwitched += (_, account) => OnAccountSwitchedEventHandler?.Invoke(this, account);
            ViewModel.RequestClose += (_, _) =>
            {
                _closing = true;
                Close();
            };

            DataContext = ViewModel;
        }

        private void AccountListView_OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
                return;

            if (FindAncestor<ListViewItem>((DependencyObject)e.OriginalSource) == null)
                return;

            ViewModel.SelectAccountCommand.Execute(ViewModel.SelectedAccount);
        }

        private void AccountSwitcher_OnDeactivated(object sender, EventArgs e)
        {
            if (!_closing)
            {
                _closing = true;
                Close();
            }
        }

        private void AccountListView_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            this.startPoint = e.GetPosition(null);
            this.draggedItem = FindAncestor<ListViewItem>((DependencyObject)e.OriginalSource);

            if (this.draggedItem == null)
                return;

            this.draggedItem.IsSelected = true;
        }

        private void AccountListView_OnPreviewMouseMove(object sender, MouseEventArgs e)
        {
            var mousePos = e.GetPosition(null);
            var diff = this.startPoint - mousePos;

            if (sender is ListView listView &&
                FindAncestor<ListViewItem>((DependencyObject)e.OriginalSource) is ListViewItem listViewItem &&
                listView.ItemContainerGenerator.ItemFromContainer(listViewItem) is AccountSwitcherEntry accountEntry &&
                e.LeftButton == MouseButtonState.Pressed &&
                (this.draggedItem != null && (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance || Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)))
            {
                var data = new DataObject("AccountSwitcherEntry", accountEntry);
                DragDrop.DoDragDrop(listViewItem, data, DragDropEffects.Move);
            }
        }

        private void AccountListView_OnDrop(object sender, DragEventArgs e)
        {
            if (this.draggedItem == null)
                return;

            var targetItem = FindAncestor<ListViewItem>((DependencyObject)e.OriginalSource);

            if (targetItem == null)
                return;

            var targetIndex = AccountListView.ItemContainerGenerator.IndexFromContainer(targetItem);
            var draggedIndex = AccountListView.ItemContainerGenerator.IndexFromContainer(this.draggedItem);

            this.draggedItem = null;

            if (targetIndex < 0 || draggedIndex < 0)
                return;

            ViewModel.MoveAccount(draggedIndex, targetIndex);
        }

        private static T FindAncestor<T>(DependencyObject current) where T : DependencyObject
        {
            do
            {
                if (current is T ancestor)
                    return ancestor;

                current = VisualTreeHelper.GetParent(current);
            }
            while (current != null);

            return null;
        }
    }
}
