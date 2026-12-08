#nullable enable

using System;
using System.Collections.ObjectModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using CheapLoc;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using XIVLauncher.Accounts;
using XIVLauncher.Common;
using XIVLauncher.Services;

namespace XIVLauncher.Windows.ViewModel
{
    public class AccountSwitcherViewModel : ViewModelBase
    {
        private readonly AccountManager? _accountManager;
        private readonly IDialogService? _dialogServiceOverride;
        private readonly IShortcutService? _shortcutServiceOverride;

        private AccountSwitcherEntry? _selectedAccount;

        public event EventHandler<XivAccount>? AccountSwitched;
        public event EventHandler? RequestClose;

        public AccountSwitcherViewModel()
            : this(null)
        {
        }

        public AccountSwitcherViewModel(
            AccountManager? accountManager,
            IDialogService? dialogService = null,
            IShortcutService? shortcutService = null)
        {
            _accountManager = accountManager;
            _dialogServiceOverride = dialogService;
            _shortcutServiceOverride = shortcutService;

            SetupLoc();

            SelectAccountCommand = new RelayCommand<AccountSwitcherEntry?>(SelectAccount, entry => entry != null);
            RemoveAccountCommand = new RelayCommand<AccountSwitcherEntry?>(RemoveAccount, entry => entry != null);
            CreateDesktopShortcutCommand = new RelayCommand<AccountSwitcherEntry?>(CreateDesktopShortcut, entry => entry != null);

            LoadEntries();
        }

        private IDialogService DialogService => _dialogServiceOverride ?? AppServices.Dialog;
        private IShortcutService ShortcutService => _shortcutServiceOverride ?? AppServices.Shortcut;

        public ObservableCollection<AccountSwitcherEntry> Accounts { get; } = new();

        public AccountSwitcherEntry? SelectedAccount
        {
            get => _selectedAccount;
            set
            {
                if (SetProperty(ref _selectedAccount, value))
                {
                    SelectAccountCommand.NotifyCanExecuteChanged();
                    RemoveAccountCommand.NotifyCanExecuteChanged();
                    CreateDesktopShortcutCommand.NotifyCanExecuteChanged();
                }
            }
        }

        public IRelayCommand<AccountSwitcherEntry?> SelectAccountCommand { get; }
        public IRelayCommand<AccountSwitcherEntry?> RemoveAccountCommand { get; }
        public IRelayCommand<AccountSwitcherEntry?> CreateDesktopShortcutCommand { get; }

        public void LoadEntries()
        {
            if (_accountManager == null)
                return;

            Accounts.Clear();

            foreach (var accountManagerAccount in _accountManager.Accounts)
            {
                var entry = new AccountSwitcherEntry(accountManagerAccount, _ => _accountManager.Save());
                Accounts.Add(entry);
            }

            _accountManager.Save();

            _ = RefreshEntriesAsync();
        }

        public async Task RefreshEntriesAsync()
        {
            var entries = Accounts.ToList();
            var tasks = entries.Select(async entry =>
            {
                try
                {
                    if (string.IsNullOrEmpty(entry.Account.ThumbnailUrl))
                        entry.Account.ThumbnailUrl = entry.Account.FindCharacterThumb();

                    await entry.UpdateProfileImageAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Failed to update profile image for account {AccountId}", entry.Account.Id);
                }
            });

            await Task.WhenAll(tasks).ConfigureAwait(false);
        }

        public void MoveAccount(int oldIndex, int newIndex)
        {
            if (oldIndex < 0 || newIndex < 0 || oldIndex >= Accounts.Count || newIndex >= Accounts.Count || oldIndex == newIndex)
                return;

            Accounts.Move(oldIndex, newIndex);

            if (_accountManager == null)
                return;

            _accountManager.Accounts.Clear();
            foreach (var entry in Accounts)
                _accountManager.Accounts.Add(entry.Account);

            _accountManager.Save();
        }

        private void SelectAccount(AccountSwitcherEntry? entry)
        {
            if (entry == null)
                return;

            AccountSwitched?.Invoke(this, entry.Account);
            RequestClose?.Invoke(this, EventArgs.Empty);
        }

        private void RemoveAccount(AccountSwitcherEntry? entry)
        {
            if (entry == null)
                return;

            _accountManager?.RemoveAccount(entry.Account);
            Accounts.Remove(entry);

            if (ReferenceEquals(SelectedAccount, entry))
                SelectedAccount = null;
        }

        private void CreateDesktopShortcut(AccountSwitcherEntry? entry)
        {
            if (entry == null)
                return;

            try
            {
                var thumbnailPath = Assembly.GetEntryAssembly()?.Location;

                if (!string.IsNullOrEmpty(entry.Account.ThumbnailUrl) && entry.ProfileImageBytes is { Length: > 0 } profileBytes)
                {
                    var thumbnailDirectory = Path.Combine(Paths.RoamingPath, "profileIcons");
                    Directory.CreateDirectory(thumbnailDirectory);

                    var safeId = SanitizeFileName(entry.Account.Id);
                    thumbnailPath = Path.Combine(thumbnailDirectory, $"{safeId}.ico");
                    ProfileIconHelper.SavePngBytesAsIcon(profileBytes, thumbnailPath);
                }

                var parentDir = new DirectoryInfo(Environment.CurrentDirectory).Parent;
                var targetPath = parentDir != null
                    ? Path.Combine(parentDir.FullName, "XIVLauncherCN.exe")
                    : Path.Combine(Environment.CurrentDirectory, "XIVLauncherCN.exe");

                ShortcutService.CreateDesktopShortcut(
                    shortcutName: $"XIVLauncherCN - {entry.Account.UserName}",
                    targetPath: targetPath,
                    arguments: $"--account={entry.Account.Id}",
                    description: $"Open XIVLauncher with the \"{entry.Account.UserName}\" Sdo account.",
                    iconPath: thumbnailPath,
                    workingDirectory: Environment.CurrentDirectory);

                DialogService.Show(
                    Loc.Localize("AccountSwitcherShortcutCreated", "Desktop shortcut created."),
                    "XIVLauncherCN",
                    DialogButtons.OK,
                    DialogIcon.Information,
                    showHelpLinks: false,
                    showDiscordLink: false);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to create desktop shortcut for account {AccountId}", entry.Account.Id);
                DialogService.Show(
                    ex.Message,
                    "XIVLauncherCN",
                    DialogButtons.OK,
                    DialogIcon.Error,
                    showHelpLinks: false,
                    showDiscordLink: false);
            }
        }

        private static string SanitizeFileName(string name)
        {
            var invalidChars = Path.GetInvalidFileNameChars();
            return new string(name.Select(c => invalidChars.Contains(c) ? '_' : c).ToArray());
        }

        private void SetupLoc()
        {
            AccountSwitcherSetProfilePicLoc = Loc.Localize("AccountSwitcherSetProfilePic", "Set profile picture");
            AccountSwitcherCreateShortcutLoc = Loc.Localize("AccountSwitcherCreateShortcut", "Create desktop shortcut");
            RemoveLoc = Loc.Localize("Remove", "Remove");
            AccountSwitcherDontSavePasswordLoc = Loc.Localize("AccountSwitcherDontSavePassword", "Don't save password");
        }

        public string AccountSwitcherSetProfilePicLoc { get; private set; } = string.Empty;
        public string AccountSwitcherCreateShortcutLoc { get; private set; } = string.Empty;
        public string RemoveLoc { get; private set; } = string.Empty;
        public string AccountSwitcherDontSavePasswordLoc { get; private set; } = string.Empty;
    }

    internal static class ProfileIconHelper
    {
        // https://stackoverflow.com/questions/11434673/bitmap-save-to-save-an-icon-actually-saves-a-png
        public static void SavePngBytesAsIcon(byte[] imageBytes, string filePath)
        {
            using var ms = new MemoryStream(imageBytes);
            using var sourceBitmap = new Bitmap(ms);
            using var fs = new FileStream(filePath, FileMode.Create);

            // ICO header
            fs.WriteByte(0); fs.WriteByte(0);
            fs.WriteByte(1); fs.WriteByte(0);
            fs.WriteByte(1); fs.WriteByte(0);

            // Image size
            fs.WriteByte((byte)sourceBitmap.Width);
            fs.WriteByte((byte)sourceBitmap.Height);
            // Palette
            fs.WriteByte(0);
            // Reserved
            fs.WriteByte(0);
            // Number of color planes
            fs.WriteByte(0); fs.WriteByte(0);
            // Bits per pixel
            fs.WriteByte(32); fs.WriteByte(0);

            // Data size, will be written after the data
            fs.WriteByte(0);
            fs.WriteByte(0);
            fs.WriteByte(0);
            fs.WriteByte(0);

            // Offset to image data, fixed at 22
            fs.WriteByte(22);
            fs.WriteByte(0);
            fs.WriteByte(0);
            fs.WriteByte(0);

            // Writing actual data
            sourceBitmap.Save(fs, ImageFormat.Png);

            // Getting data length (file length minus header)
            var len = fs.Length - 22;

            // Write it in the correct place
            fs.Seek(14, SeekOrigin.Begin);
            fs.WriteByte((byte)len);
            fs.WriteByte((byte)(len >> 8));
            fs.WriteByte((byte)(len >> 16));
            fs.WriteByte((byte)(len >> 24));
        }
    }
}
