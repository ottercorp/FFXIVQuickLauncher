#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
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
        public event EventHandler<XivAccount>? AccountRemoved;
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

            AccountRemoved?.Invoke(this, entry.Account);
        }

        private void CreateDesktopShortcut(AccountSwitcherEntry? entry)
        {
            if (entry == null)
                return;

            try
            {
                var thumbnailPath = Environment.ProcessPath;

                if (!string.IsNullOrEmpty(entry.Account.ThumbnailUrl) && entry.ProfileImageBytes is { Length: > 0 } profileBytes)
                {
                    var thumbnailDirectory = Path.Combine(Paths.RoamingPath, "profileIcons");
                    Directory.CreateDirectory(thumbnailDirectory);

                    var safeId = SanitizeFileName(entry.Account.Id);
                    var customIconPath = Path.Combine(thumbnailDirectory, $"{safeId}.ico");
                    if (ProfileIconHelper.SavePngBytesAsIcon(profileBytes, customIconPath))
                        thumbnailPath = customIconPath;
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
        private static ReadOnlySpan<byte> PngSignature => new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        public static bool SavePngBytesAsIcon(byte[] imageBytes, string filePath)
        {
            // PNG header: 8-byte signature + IHDR chunk (4 len + 4 "IHDR" + 4 width + 4 height)
            if (imageBytes.Length < 24 || !imageBytes.AsSpan(0, 8).SequenceEqual(PngSignature))
                return false;

            var width = BinaryPrimitives.ReadInt32BigEndian(imageBytes.AsSpan(16, 4));
            var height = BinaryPrimitives.ReadInt32BigEndian(imageBytes.AsSpan(20, 4));
            if (width <= 0 || height <= 0)
                return false;

            using var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write);

            // ICO header (6 bytes)
            fs.WriteByte(0); fs.WriteByte(0);
            fs.WriteByte(1); fs.WriteByte(0);
            fs.WriteByte(1); fs.WriteByte(0);

            // Directory entry (16 bytes): width/height 0 means 256 in ICO format
            fs.WriteByte(width >= 256 ? (byte)0 : (byte)width);
            fs.WriteByte(height >= 256 ? (byte)0 : (byte)height);
            fs.WriteByte(0); // Palette
            fs.WriteByte(0); // Reserved
            fs.WriteByte(0); fs.WriteByte(0); // Color planes
            fs.WriteByte(32); fs.WriteByte(0); // Bits per pixel

            Span<byte> dword = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(dword, imageBytes.Length);
            fs.Write(dword);

            BinaryPrimitives.WriteInt32LittleEndian(dword, 22);
            fs.Write(dword);

            fs.Write(imageBytes, 0, imageBytes.Length);
            return true;
        }
    }
}
