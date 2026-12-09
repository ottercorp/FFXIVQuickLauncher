#nullable enable

using System;
using Avalonia.Controls;
using XIVLauncher.Accounts;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Views
{
    public partial class AccountSwitcherWindow : Window
    {
        public event EventHandler<XivAccount>? OnAccountSwitchedEventHandler;

        public AccountSwitcherViewModel? ViewModel => DataContext as AccountSwitcherViewModel;

        public AccountSwitcherWindow()
        {
            InitializeComponent();
        }

        public AccountSwitcherWindow(AccountManager manager)
            : this()
        {
            var viewModel = new AccountSwitcherViewModel(manager);
            viewModel.AccountSwitched += (_, account) => OnAccountSwitchedEventHandler?.Invoke(this, account);
            viewModel.RequestClose += (_, _) => Close();
            DataContext = viewModel;
        }
    }
}
