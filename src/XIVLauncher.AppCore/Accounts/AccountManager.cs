#nullable enable
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using Serilog;
using XIVLauncher.Common;
using XIVLauncher.Settings;
using SQLite;
using XIVLauncher.Accounts.Cred;
using XIVLauncher.Accounts.Cred.CredProviders;
using System.Threading.Tasks;
using XIVLauncher.Services;
namespace XIVLauncher.Accounts
{
    public class AccountManager
    {
        private readonly object syncRoot = new();

        private SQLiteConnection? db;

        public ObservableCollection<XivAccount> Accounts;

        public XivAccount CurrentAccount
        {
            get
            {
                return Accounts.Count > 1 ? Accounts.FirstOrDefault(a => a.Id == _setting.CurrentAccountId) : Accounts.FirstOrDefault();
            }
            set => _setting.CurrentAccountId = value.Id;
        }

        private readonly ILauncherSettingsV3 _setting;
        private readonly IDialogService? _dialogService;
        private IDialogService DialogService => _dialogService ?? AppServices.Dialog;

        private readonly CredData CredData;
        private CredType? CurrentCredType;
        public ICredProvider CredProvider { get; private set; }

        public AccountManager(ILauncherSettingsV3 setting, IDialogService? dialogService = null)
        {
            Load();

            _setting = setting;
            _dialogService = dialogService;

            var credPath = Path.Combine(Paths.RoamingPath, "cred.json");
            this.CredData = new CredData("XIVLauncherCN", credPath);

            Accounts.CollectionChanged += Accounts_CollectionChanged;
            _ = InitializeCredTypeAsync(setting.CredType.GetValueOrDefault(CredType.WindowsCredManager));
        }

        private async Task InitializeCredTypeAsync(CredType type)
        {
            try
            {
                await ChangeCredTypeAsync(type).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to initialize credential type {CredType}", type);
            }
        }

        public async Task<string> Encrypt(string text)
        {
            try
            {
                if (text is null)
                    return null;

                if (this.CredProvider == null)
                {
                    throw new Exception("CredProvider is null");
                }
                return await this.CredProvider.Encrypt(text);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to encrypt text");
                DialogService.Show(
                    ex.ToString(),
                    "XIVLauncher Error", DialogButtons.OK, DialogIcon.Error);
            }
            return null;
        }

        public async Task<string> Decrypt(string text)
        {
            try
            {
                if (text is null)
                    return null;

                if (this.CredProvider == null)
                {
                    throw new Exception("CredProvider is null");
                }
                return await this.CredProvider.Decrypt(text);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to encrypt text");
                DialogService.Show(
                    ex.ToString(),
                    "XIVLauncher Error", DialogButtons.OK, DialogIcon.Error);
            }
            return null;
        }


        public async Task ChangeCredTypeAsync(CredType? type)
        {
            if (type == null || type == this.CurrentCredType)
                return;
            var oldCred = this.CredProvider;
            var newCred = GetCredProvider(type.Value);
            var isSupported = await newCred.IsSupported();
            if (!isSupported)
            {
                throw new Exception($"Cred type: {type} not supported");
            }

            if (oldCred != null)
            {
                var testText = EncryptionHelper.GetRandomHexString(32);
                var encrypted = await newCred.Encrypt(testText);
                var decrypted = await newCred.Decrypt(encrypted);
                if (testText != decrypted)
                {
                    throw new Exception($"Cred type: {type} test failed");
                }
            }

            if (oldCred == null)
            {
                this.CurrentCredType = type;
                this.CredProvider = newCred;
                return;
            }

            Log.Information($"Change cred type from {this.CurrentCredType} to {type}");
            foreach (var item in Accounts)
            {
                if (item.AutoLoginSessionKey != null)
                {
                    try
                    {
                        var sessionKey = await oldCred.Decrypt(item.AutoLoginSessionKey);
                        item.AutoLoginSessionKey = await newCred.Encrypt(sessionKey);
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, $"Failed to change {item.Id}.AutoLoginSessionKey");
                    }
                }

                if (item.TestSID != null)
                {
                    try
                    {
                        var testSid = await oldCred.Decrypt(item.TestSID);
                        item.TestSID = await newCred.Encrypt(testSid);
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, $"Failed to change {item.Id}.TestSID");
                    }
                }

                if (item.NSessionId != null)
                {
                    try
                    {
                        var nSessionId = await oldCred.Decrypt(item.NSessionId);
                        item.NSessionId = await newCred.Encrypt(nSessionId);
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, $"Failed to change {item.Id}.NSessionId");
                    }
                }
            }

            this.CurrentCredType = type;
            this.CredProvider = newCred;
            Log.Information($"Changed cred type from {this.CurrentCredType} to {type} successfully");
            Save();
        }

        private ICredProvider GetCredProvider(CredType type)
        {
            switch (type)
            {
                case CredType.WindowsCredManager:
                    return new CredentialManager(this.CredData);
                case CredType.WindowsHello:
                    return new WindowsHello(this.CredData);
                case CredType.NoEncryption:
                    return new NoCred(this.CredData);
            }
            return null;
        }

        private void Accounts_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            Save();
        }

        public void AddAccount(XivAccount account)
        {
            if (string.IsNullOrEmpty(account.UserName) || string.IsNullOrEmpty(account.Id))
            {
                throw new Exception($"UserName:{account.UserName} Id:{account.Id} 不能为空");
            }

            var existingAccount = Accounts.FirstOrDefault(a => a.Equals(account));

            Log.Verbose($"existingAccount: {existingAccount?.Id}");

            if (existingAccount != null)
            {
                Log.Verbose("Updating account...");
                existingAccount.Id = account.Id;
                existingAccount.Password = account.Password;
                existingAccount.AutoLogin = account.AutoLogin;
                existingAccount.AutoLoginSessionKey = account.AutoLoginSessionKey;
                existingAccount.TestSID = account.TestSID;
                existingAccount.AreaName = account.AreaName;
                existingAccount.NSessionId = account.NSessionId;
                return;
            }
            else
            {
                Accounts.Add(account);
            }
        }

        public void RemoveAccount(XivAccount account)
        {
            account.Password = string.Empty;
            Accounts.Remove(account);

            lock (this.syncRoot)
            {

                this.db.RunInTransaction(() =>
                {
                    var record = this.db.Table<XivAccount>().FirstOrDefault(a => a.Id == account.Id);
                    if (record != null)
                    {
                        this.db.Delete(account);
                    }
                });
            }
        }

        #region SaveLoad

        private static readonly string DatabasePath = Path.Combine(Paths.RoamingPath, "accounts.db");

        public void Save(XivAccount account)
        {
            lock (this.syncRoot)
            {

                this.db.RunInTransaction(() =>
                {
                    var record = this.db.Table<XivAccount>().FirstOrDefault(a => a.Id == account.Id);
                    if (record == null)
                    {
                        this.db.Insert(account);
                    }
                    else
                    {
                        record = account;
                        this.db.Update(record);
                    }
                });
            }
        }

        public void Save()
        {
            foreach (var item in Accounts)
            {
                this.Save(item);
            }
        }

        public void SetupDb()
        {
            this.db = new SQLiteConnection(DatabasePath,
                   SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.Create | SQLiteOpenFlags.FullMutex);
            this.db.CreateTable<XivAccount>();
        }

        public void Load()
        {
            try
            {
                this.SetupDb();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load VFS database, starting fresh");

                if (File.Exists(DatabasePath))
                    File.Delete(DatabasePath);

                this.SetupDb();

            }

            // If the file is corrupted, this will be null anyway
            Accounts ??= new ObservableCollection<XivAccount>(this.db.Table<XivAccount>());

            var invalidAccounts = Accounts
                .Where(account => string.IsNullOrEmpty(account.UserName) || string.IsNullOrEmpty(account.Id))
                .ToList();

            foreach (var account in invalidAccounts)
            {
                Accounts.Remove(account);
            }
        }

        #endregion
    }
}
