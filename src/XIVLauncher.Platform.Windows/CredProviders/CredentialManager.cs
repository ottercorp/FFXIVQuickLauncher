using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using XIVLauncher.Accounts.Cred;

namespace XIVLauncher.Platform.Windows.CredProviders;

public partial class CredentialManager : ICredProvider
{
    public string GetName() => "凭据管理器";
    public string GetDescription() => "使用系统自带的凭据管理器";

    private CredData Cred { get; init; }
    private EncryptionHelper? EncryptionHelper;

    public CredentialManager(CredData cred)
    {
        this.Cred = cred;
    }

    public Task ClearCache()
    {
        this.EncryptionHelper = null;
        return Task.CompletedTask;
    }

    public Task<string?> Decrypt(string? text)
    {
        this.EncryptionHelper ??= GetEncryptionHelper();
        if (text == null)
        {
            return Task.FromResult<string?>(null);
        }
        return Task.FromResult<string?>(this.EncryptionHelper.DecryptString(text));
    }

    public Task<string?> Encrypt(string? text)
    {
        this.EncryptionHelper ??= GetEncryptionHelper();
        if (text == null)
        {
            return Task.FromResult<string?>(null);
        }
        return Task.FromResult<string?>(this.EncryptionHelper.EncryptString(text));
    }

    public EncryptionHelper GetEncryptionHelper()
    {
        return new EncryptionHelper(Encoding.UTF8.GetBytes(GetPassword()), Convert.FromBase64String(Cred.LoginSalt));
    }

    public string GetPassword()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Windows Credential Manager is only supported on Windows.");

        var target = $"{Cred.PackageName}-{Cred.Account}";
        var existing = NativeCredStore.ReadPassword(target);
        if (existing != null)
        {
            return existing;
        }

        try
        {
            NativeCredStore.Delete(target);
        }
        catch (Exception)
        {
            // ignored
        }

        var password = EncryptionHelper.GetRandomHexString(128);
        NativeCredStore.WritePassword(target, Cred.Account, password);
        return password;
    }

    public Task<bool> IsSupported()
    {
        return Task.FromResult(OperatingSystem.IsWindows());
    }

    public Task Unregister()
    {
        if (OperatingSystem.IsWindows())
        {
            NativeCredStore.Delete($"{Cred.PackageName}-{Cred.Account}");
        }
        return Task.CompletedTask;
    }

    private static unsafe partial class NativeCredStore
    {
        private const uint CredTypeGeneric = 1;
        private const uint CredPersistEnterprise = 3;
        private const int ErrorNotFound = 1168;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeCredential
        {
            public uint Flags;
            public uint Type;
            public char* TargetName;
            public char* Comment;
            public uint LastWrittenLow;
            public uint LastWrittenHigh;
            public uint CredentialBlobSize;
            public byte* CredentialBlob;
            public uint Persist;
            public uint AttributeCount;
            public IntPtr Attributes;
            public char* TargetAlias;
            public char* UserName;
        }

        [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool CredReadW(string target, uint type, uint reservedFlag, out IntPtr credentialPtr);

        [LibraryImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool CredWriteW(in NativeCredential userCredential, uint flags);

        [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool CredDeleteW(string target, uint type, uint flags);

        [LibraryImport("advapi32.dll")]
        private static partial void CredFree(IntPtr buffer);

        public static string? ReadPassword(string target)
        {
            if (!CredReadW(target, CredTypeGeneric, 0, out var credPtr))
            {
                var err = Marshal.GetLastPInvokeError();
                if (err == ErrorNotFound)
                    return null;
                throw new Win32Exception(err, $"CredReadW failed for '{target}'.");
            }

            try
            {
                ref var cred = ref *(NativeCredential*)credPtr;
                if (cred.CredentialBlobSize < 2 || cred.CredentialBlob == null)
                    return null;

                return new string((char*)cred.CredentialBlob, 0, (int)(cred.CredentialBlobSize / 2));
            }
            finally
            {
                CredFree(credPtr);
            }
        }

        public static void WritePassword(string target, string userName, string password)
        {
            var blobBytes = Encoding.Unicode.GetBytes(password);
            fixed (char* pTarget = target)
            fixed (char* pUserName = userName)
            fixed (byte* pBlob = blobBytes)
            {
                var cred = new NativeCredential
                {
                    Type = CredTypeGeneric,
                    TargetName = pTarget,
                    CredentialBlobSize = (uint)blobBytes.Length,
                    CredentialBlob = pBlob,
                    Persist = CredPersistEnterprise,
                    UserName = pUserName,
                };

                if (!CredWriteW(in cred, 0))
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError(), $"CredWriteW failed for '{target}'.");
                }
            }
        }

        public static void Delete(string target)
        {
            if (!CredDeleteW(target, CredTypeGeneric, 0))
            {
                var err = Marshal.GetLastPInvokeError();
                if (err != ErrorNotFound)
                    throw new Win32Exception(err, $"CredDeleteW failed for '{target}'.");
            }
        }
    }
}
