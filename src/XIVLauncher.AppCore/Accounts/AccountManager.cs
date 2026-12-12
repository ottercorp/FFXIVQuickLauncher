#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Serilog;
using XIVLauncher.Common;
using XIVLauncher.Settings;
using XIVLauncher.Accounts.Cred;
using XIVLauncher.Accounts.Cred.CredProviders;
using System.Threading.Tasks;
using XIVLauncher.Services;
namespace XIVLauncher.Accounts
{
    public class AccountManager
    {
        private readonly object syncRoot = new();

        private SqliteConnection? db;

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
        private readonly Task _credInitTask;
        private CredType? CurrentCredType;
        public ICredProvider CredProvider { get; private set; }

        public AccountManager(ILauncherSettingsV3 setting, IDialogService? dialogService = null)
        {
            Load();

            _setting = setting;
            _dialogService = dialogService;

            MigrateLegacyWeGameSidAccounts();

            var credPath = Path.Combine(Paths.RoamingPath, "cred.json");
            this.CredData = new CredData("XIVLauncherCN", credPath);

            Accounts.CollectionChanged += Accounts_CollectionChanged;
            _credInitTask = InitializeCredTypeAsync(AppServices.Platform.GetCredentialType(setting.CredType));
        }

        /// <summary>
        /// 等待凭据加解密提供程序初始化完成，避免启动阶段自动登录触发空引用竞态。
        /// </summary>
        public Task EnsureCredProviderInitializedAsync()
        {
            return _credInitTask ?? Task.CompletedTask;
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

        /// <summary>
        /// 旧版本的 WeGameSid 账号类型 (XivAccountType = 2) 已合并入 WeGame。
        /// 把这些历史记录就地迁移为 WeGame: 回填 LoginAccount、重算 Id、更新 CurrentAccountId。
        /// 旧 SID 来自进程读取, 多已过期且无法刷新(LoginBySid 不校验会导致进游戏才失败), 直接清空;
        /// 升级后首次登录会重新抓包换票, 并按新逻辑同时补存 token 与新的 SID。
        /// </summary>
        private void MigrateLegacyWeGameSidAccounts()
        {
            const int legacyWeGameSid = 2;
            var migrated = false;

            foreach (var account in Accounts)
            {
                if ((int)account.AccountType != legacyWeGameSid)
                    continue;

                var oldId = account.Id;
                account.AccountType = XivAccountType.WeGame;
                if (string.IsNullOrEmpty(account.LoginAccount))
                    account.LoginAccount = account.SndaId;
                account.TestSID = null;
                account.GenerateId();

                if (_setting.CurrentAccountId == oldId)
                    _setting.CurrentAccountId = account.Id;

                // 用 index (真正的主键) 就地更新, 避免 Id 变化导致 Save() 误插入重复行。
                lock (this.syncRoot)
                {
                    using var tx = this.db!.BeginTransaction();
                    UpdateAccount(account, tx);
                    tx.Commit();
                }

                migrated = true;
                Log.Information("迁移旧 WeGameSid 账号 {OldId} -> {NewId}", oldId, account.Id);
            }

            if (migrated)
                Log.Information("旧 WeGameSid 账号迁移完成");
        }

        public async Task<string> Encrypt(string text)
        {
            try
            {
                if (text is null)
                    return null;

                if (this.CredProvider == null && _credInitTask != null)
                {
                    await _credInitTask.ConfigureAwait(false);
                }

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

                if (this.CredProvider == null && _credInitTask != null)
                {
                    await _credInitTask.ConfigureAwait(false);
                }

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
            var newCred = GetCredProvider(type.Value) ?? throw new NotSupportedException($"Cred type: {type} not supported");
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
                case CredType.WindowsHello:
                case CredType.LocalKey:
                    return AppServices.Platform.CreateCredProvider(type, this.CredData);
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
                existingAccount.SndaId = account.SndaId;
                existingAccount.LoginAccount = account.LoginAccount;
                existingAccount.Password = account.Password;
                existingAccount.AutoLogin = account.AutoLogin;
                existingAccount.AutoLoginSessionKey = account.AutoLoginSessionKey;
                existingAccount.KeepLoginKey = account.KeepLoginKey;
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

        /// <summary>
        /// 抓包换票以 thridUserId 作账号标识新建记录; 而迁移遗留的旧 WeGameSid 账号以 SndaId 作标识、
        /// 且凭据已被清空(空壳)。二者 SndaId 相同但标识不同, 会并存成重复条目。
        /// 这里在成功保存/更新账号后, 删除与之同 SndaId、无任何凭据(Password/TestSID 皆空)的其它 WeGame 空壳账号。
        /// </summary>
        public void RemoveEmptyWeGameShells(XivAccount keptAccount)
        {
            if (keptAccount == null || keptAccount.AccountType != XivAccountType.WeGame || string.IsNullOrEmpty(keptAccount.SndaId))
                return;

            var shells = Accounts
                         .Where(a => a.AccountType == XivAccountType.WeGame
                                     && a.Id != keptAccount.Id
                                     && a.SndaId == keptAccount.SndaId
                                     && string.IsNullOrEmpty(a.Password)
                                     && string.IsNullOrEmpty(a.TestSID))
                         .ToList();

            foreach (var shell in shells)
            {
                Log.Information("清理同 SndaId 空壳 WeGame 账号 {Id}", shell.Id);
                RemoveAccount(shell);
            }
        }

        public void RemoveAccount(XivAccount account)
        {
            account.Password = string.Empty;
            Accounts.Remove(account);

            lock (this.syncRoot)
            {
                using var tx = this.db!.BeginTransaction();
                using var cmd = this.db.CreateCommand();
                cmd.Transaction = tx;
                if (account.index > 0)
                {
                    cmd.CommandText = @"DELETE FROM ""XivAccount"" WHERE ""Id"" = $id OR ""index"" = $index;";
                    cmd.Parameters.AddWithValue("$index", account.index);
                }
                else
                {
                    cmd.CommandText = @"DELETE FROM ""XivAccount"" WHERE ""Id"" = $id;";
                }
                cmd.Parameters.AddWithValue("$id", (object?)account.Id ?? DBNull.Value);
                cmd.ExecuteNonQuery();
                tx.Commit();
            }
        }

        #region SaveLoad

        private static readonly string DatabasePath = Path.Combine(Paths.RoamingPath, "accounts.db");

        public void Save(XivAccount account)
        {
            lock (this.syncRoot)
            {
                using var tx = this.db!.BeginTransaction();

                int? existingIndex = null;
                using (var findCmd = this.db.CreateCommand())
                {
                    findCmd.Transaction = tx;
                    findCmd.CommandText = @"SELECT ""index"" FROM ""XivAccount"" WHERE ""Id"" = $id LIMIT 1;";
                    findCmd.Parameters.AddWithValue("$id", (object?)account.Id ?? DBNull.Value);
                    var result = findCmd.ExecuteScalar();
                    if (result != null && result != DBNull.Value)
                        existingIndex = Convert.ToInt32(result);
                }

                if (existingIndex == null)
                {
                    InsertAccount(account, tx);
                }
                else
                {
                    account.index = existingIndex.Value;
                    UpdateAccount(account, tx);
                }

                tx.Commit();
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
            this.db?.Dispose();
            this.db = new SqliteConnection($"Data Source={DatabasePath};Mode=ReadWriteCreate;Pooling=False");
            this.db.Open();

            using (var cmd = this.db.CreateCommand())
            {
                cmd.CommandText =
                    """
                    CREATE TABLE IF NOT EXISTS "XivAccount" (
                        "index" INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
                        "Id" TEXT,
                        "SndaId" TEXT,
                        "UserDefinedName" TEXT,
                        "AccountType" INTEGER NOT NULL DEFAULT 0,
                        "LoginAccount" TEXT,
                        "AreaName" TEXT,
                        "AutoLogin" INTEGER NOT NULL DEFAULT 0,
                        "AutoLoginSessionKey" TEXT,
                        "KeepLoginKey" TEXT,
                        "Password" TEXT,
                        "TestSID" TEXT,
                        "NSessionId" TEXT
                    );
                    """;
                cmd.ExecuteNonQuery();
            }

            EnsureAccountColumns();
        }

        private void EnsureAccountColumns()
        {
            var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = this.db!.CreateCommand())
            {
                cmd.CommandText = @"PRAGMA table_info(""XivAccount"");";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    if (!reader.IsDBNull(1))
                        existingColumns.Add(reader.GetString(1));
                }
            }

            var requiredColumns = new (string Name, string Definition)[]
            {
                ("Id", "TEXT"),
                ("SndaId", "TEXT"),
                ("UserDefinedName", "TEXT"),
                ("AccountType", "INTEGER NOT NULL DEFAULT 0"),
                ("LoginAccount", "TEXT"),
                ("AreaName", "TEXT"),
                ("AutoLogin", "INTEGER NOT NULL DEFAULT 0"),
                ("AutoLoginSessionKey", "TEXT"),
                ("KeepLoginKey", "TEXT"),
                ("Password", "TEXT"),
                ("TestSID", "TEXT"),
                ("NSessionId", "TEXT"),
            };

            foreach (var (name, def) in requiredColumns)
            {
                if (existingColumns.Contains(name))
                    continue;

                using var alterCmd = this.db.CreateCommand();
                alterCmd.CommandText = $"ALTER TABLE \"XivAccount\" ADD COLUMN \"{name}\" {def};";
                alterCmd.ExecuteNonQuery();
            }
        }

        private List<XivAccount> LoadAllAccounts()
        {
            var list = new List<XivAccount>();
            using var cmd = this.db!.CreateCommand();
            cmd.CommandText =
                """
                SELECT "index", "Id", "SndaId", "UserDefinedName", "AccountType", "LoginAccount",
                       "AreaName", "AutoLogin", "AutoLoginSessionKey", "KeepLoginKey",
                       "Password", "TestSID", "NSessionId"
                FROM "XivAccount";
                """;

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var account = new XivAccount
                {
                    index = reader.GetInt32(0),
                    Id = reader.IsDBNull(1) ? null : reader.GetString(1),
                    SndaId = reader.IsDBNull(2) ? null : reader.GetString(2),
                    UserDefinedName = reader.IsDBNull(3) ? null : reader.GetString(3),
                    AccountType = (XivAccountType)reader.GetInt32(4),
                    LoginAccount = reader.IsDBNull(5) ? null : reader.GetString(5),
                    AreaName = reader.IsDBNull(6) ? null : reader.GetString(6),
                    AutoLogin = !reader.IsDBNull(7) && reader.GetInt32(7) != 0,
                    AutoLoginSessionKey = reader.IsDBNull(8) ? null : reader.GetString(8),
                    KeepLoginKey = reader.IsDBNull(9) ? null : reader.GetString(9),
                    Password = reader.IsDBNull(10) ? null : reader.GetString(10),
                    TestSID = reader.IsDBNull(11) ? null : reader.GetString(11),
                    NSessionId = reader.IsDBNull(12) ? null : reader.GetString(12),
                };
                list.Add(account);
            }

            return list;
        }

        private void InsertAccount(XivAccount account, SqliteTransaction tx)
        {
            using var cmd = this.db!.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText =
                """
                INSERT INTO "XivAccount" (
                    "Id", "SndaId", "UserDefinedName", "AccountType", "LoginAccount",
                    "AreaName", "AutoLogin", "AutoLoginSessionKey", "KeepLoginKey",
                    "Password", "TestSID", "NSessionId"
                ) VALUES (
                    $id, $sndaId, $userDefinedName, $accountType, $loginAccount,
                    $areaName, $autoLogin, $autoLoginSessionKey, $keepLoginKey,
                    $password, $testSid, $nSessionId
                );
                SELECT last_insert_rowid();
                """;
            BindAccountParameters(cmd, account);
            var insertedId = cmd.ExecuteScalar();
            if (insertedId != null && insertedId != DBNull.Value)
                account.index = Convert.ToInt32(insertedId);
        }

        private void UpdateAccount(XivAccount account, SqliteTransaction tx)
        {
            using var cmd = this.db!.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText =
                """
                UPDATE "XivAccount" SET
                    "Id" = $id,
                    "SndaId" = $sndaId,
                    "UserDefinedName" = $userDefinedName,
                    "AccountType" = $accountType,
                    "LoginAccount" = $loginAccount,
                    "AreaName" = $areaName,
                    "AutoLogin" = $autoLogin,
                    "AutoLoginSessionKey" = $autoLoginSessionKey,
                    "KeepLoginKey" = $keepLoginKey,
                    "Password" = $password,
                    "TestSID" = $testSid,
                    "NSessionId" = $nSessionId
                WHERE "index" = $index;
                """;
            BindAccountParameters(cmd, account);
            cmd.Parameters.AddWithValue("$index", account.index);
            cmd.ExecuteNonQuery();
        }

        private static void BindAccountParameters(SqliteCommand cmd, XivAccount account)
        {
            cmd.Parameters.AddWithValue("$id", (object?)account.Id ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$sndaId", (object?)account.SndaId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$userDefinedName", (object?)account.UserDefinedName ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$accountType", (int)account.AccountType);
            cmd.Parameters.AddWithValue("$loginAccount", (object?)account.LoginAccount ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$areaName", (object?)account.AreaName ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$autoLogin", account.AutoLogin ? 1 : 0);
            cmd.Parameters.AddWithValue("$autoLoginSessionKey", (object?)account.AutoLoginSessionKey ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$keepLoginKey", (object?)account.KeepLoginKey ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$password", (object?)account.Password ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$testSid", (object?)account.TestSID ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$nSessionId", (object?)account.NSessionId ?? DBNull.Value);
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

                this.db?.Dispose();
                this.db = null;

                if (File.Exists(DatabasePath))
                    File.Delete(DatabasePath);

                this.SetupDb();
            }

            // If the file is corrupted, this will be null anyway
            Accounts ??= new ObservableCollection<XivAccount>(LoadAllAccounts());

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
