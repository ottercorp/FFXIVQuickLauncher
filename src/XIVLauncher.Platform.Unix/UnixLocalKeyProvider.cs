#nullable enable
using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using XIVLauncher.Accounts.Cred;
using XIVLauncher.Common;

namespace XIVLauncher.Platform.Unix;

// Native Unix deployments do not have Windows Credential Manager. Keep the per-user key
// separate from the account DB and never fall back to saving unencrypted credentials.
internal sealed class UnixLocalKeyProvider(CredData data) : ICredProvider
{
    private readonly Lazy<Task<EncryptionHelper>> helper = new(() => Task.Run(() =>
    {
        var path = Path.Combine(Paths.RoamingPath, "account.key");
        const UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        if (!File.Exists(path))
        {
            using var output = new FileStream(path, new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = ownerOnly
            });
            output.Write(RandomNumberGenerator.GetBytes(32));
        }

        if ((File.GetUnixFileMode(path) & ~ownerOnly) != 0)
            throw new UnauthorizedAccessException($"账号密钥文件权限过宽，请将 {path} 的权限设为 600。");
        var key = File.ReadAllBytes(path);
        if (key.Length != 32)
            throw new InvalidDataException("账号密钥文件无效。");
        return new EncryptionHelper(key, Convert.FromBase64String(data.LoginSalt));
    }));

    public string GetName() => "本地密钥";
    public string GetDescription() => "使用仅当前用户可读写的本地密钥保护已保存的登录信息。";
    public Task<bool> IsSupported() => Task.FromResult(true);
    public async Task<string> Encrypt(string? text)
        => (await helper.Value.ConfigureAwait(false)).EncryptString(text ?? throw new ArgumentNullException(nameof(text)));
    public async Task<string> Decrypt(string? text)
        => (await helper.Value.ConfigureAwait(false)).DecryptString(text ?? throw new ArgumentNullException(nameof(text)));
    public Task ClearCache() => Task.CompletedTask;
    public Task Unregister() => Task.CompletedTask;
}
