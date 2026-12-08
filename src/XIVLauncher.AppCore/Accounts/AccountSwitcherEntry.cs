#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using XIVLauncher.Common;

namespace XIVLauncher.Accounts
{
    public class AccountSwitcherEntry : ObservableObject
    {
        private static readonly HttpClient HttpClient = new();
        private readonly Action<AccountSwitcherEntry>? _onSaveRequested;

        public AccountSwitcherEntry()
        {
        }

        public AccountSwitcherEntry(XivAccount account, Action<AccountSwitcherEntry>? onSaveRequested = null)
        {
            Account = account ?? throw new ArgumentNullException(nameof(account));
            _onSaveRequested = onSaveRequested;
        }

        public XivAccount Account { get; set; } = null!;

        private byte[]? _profileImageBytes;
        public byte[]? ProfileImageBytes
        {
            get => _profileImageBytes;
            set => SetProperty(ref _profileImageBytes, value);
        }

        public bool DontSavePassword
        {
            get => Account != null && !Account.AutoLogin;
            set
            {
                if (Account == null || DontSavePassword == value)
                    return;

                Account.AutoLogin = !value;
                if (value)
                    Account.Password = string.Empty;

                OnPropertyChanged();
                _onSaveRequested?.Invoke(this);
            }
        }

        public async Task UpdateProfileImageAsync()
        {
            if (string.IsNullOrEmpty(Account.ThumbnailUrl))
                return;

            var cacheFolder = Path.Combine(Paths.RoamingPath, "profilePictures");
            Directory.CreateDirectory(cacheFolder);

            var uri = new Uri(Account.ThumbnailUrl);
            var cacheFile = Path.Combine(cacheFolder, uri.Segments.Last());

            byte[] imageBytes;

            if (File.Exists(cacheFile))
            {
                imageBytes = await File.ReadAllBytesAsync(cacheFile).ConfigureAwait(false);
            }
            else
            {
                imageBytes = await HttpClient.GetByteArrayAsync(uri).ConfigureAwait(false);
                await File.WriteAllBytesAsync(cacheFile, imageBytes).ConfigureAwait(false);
            }

            ProfileImageBytes = imageBytes;
        }
    }
}