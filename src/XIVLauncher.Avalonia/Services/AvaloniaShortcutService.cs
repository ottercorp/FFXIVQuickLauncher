#nullable enable

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using XIVLauncher.Services;

namespace XIVLauncher.Avalonia.Services
{
    /// <summary>
    /// Windows Shell shortcut service implemented via source-generated COM interop (<see cref="IShellLinkW"/> + <see cref="IPersistFile"/>),
    /// compatible with NativeAOT without built-in COM interop.
    /// </summary>
    public sealed partial class AvaloniaShortcutService : IShortcutService
    {
        private const int SW_SHOWNORMAL = 1;
        private const uint STGM_READ = 0;
        private const uint CLSCTX_INPROC_SERVER = 1;
        private const int MAX_PATH = 260;

        private static readonly Guid ClsidShellLink = new("00021401-0000-0000-C000-000000000046");
        private static readonly Guid IidIShellLinkW = new("000214F9-0000-0000-C000-000000000046");
        private static readonly StrategyBasedComWrappers ComWrappersInstance = new();

        public void CreateDesktopShortcut(
            string shortcutName,
            string targetPath,
            string? arguments = null,
            string? description = null,
            string? iconPath = null,
            string? workingDirectory = null)
        {
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException("Desktop shortcuts via ShellLink are only supported on Windows.");

            if (string.IsNullOrWhiteSpace(shortcutName))
                throw new ArgumentException("Shortcut name must not be empty.", nameof(shortcutName));

            if (string.IsNullOrWhiteSpace(targetPath))
                throw new ArgumentException("Target path must not be empty.", nameof(targetPath));

            var desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (!Directory.Exists(desktopDir))
                Directory.CreateDirectory(desktopDir);

            var fileName = shortcutName.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
                ? shortcutName
                : $"{shortcutName}.lnk";
            var shortcutPath = Path.Combine(desktopDir, fileName);

            var shellLink = CreateShellLink(out var ppv);
            try
            {
                shellLink.SetPath(targetPath);

                var resolvedWorkDir = string.IsNullOrWhiteSpace(workingDirectory)
                    ? Path.GetDirectoryName(targetPath) ?? string.Empty
                    : workingDirectory;
                shellLink.SetWorkingDirectory(resolvedWorkDir);
                shellLink.SetShowCmd(SW_SHOWNORMAL);

                if (!string.IsNullOrEmpty(arguments))
                    shellLink.SetArguments(arguments);

                if (!string.IsNullOrEmpty(description))
                    shellLink.SetDescription(description);

                var resolvedIcon = string.IsNullOrWhiteSpace(iconPath) ? targetPath : iconPath;
                shellLink.SetIconLocation(resolvedIcon, 0);

                var persistFile = (IPersistFile)shellLink;
                persistFile.Save(shortcutPath, true);
            }
            finally
            {
                ReleaseShellLink(shellLink, ppv);
            }
        }

        public string? GetShortcutTarget(string shortcutPath)
        {
            if (!OperatingSystem.IsWindows())
                return null;

            if (string.IsNullOrWhiteSpace(shortcutPath) || !File.Exists(shortcutPath))
                return null;

            var shellLink = CreateShellLink(out var ppv);
            try
            {
                var persistFile = (IPersistFile)shellLink;
                persistFile.Load(shortcutPath, STGM_READ);

                unsafe
                {
                    char* buffer = stackalloc char[MAX_PATH];
                    buffer[0] = '\0';
                    shellLink.GetPath(buffer, MAX_PATH, IntPtr.Zero, 0);
                    var result = new string(buffer);
                    return string.IsNullOrEmpty(result) ? null : result;
                }
            }
            finally
            {
                ReleaseShellLink(shellLink, ppv);
            }
        }

        private static IShellLinkW CreateShellLink(out IntPtr ppv)
        {
            var hr = CoCreateInstance(in ClsidShellLink, IntPtr.Zero, CLSCTX_INPROC_SERVER, in IidIShellLinkW, out ppv);
            Marshal.ThrowExceptionForHR(hr);
            return (IShellLinkW)ComWrappersInstance.GetOrCreateObjectForComInstance(ppv, CreateObjectFlags.UniqueInstance);
        }

        private static void ReleaseShellLink(IShellLinkW shellLink, IntPtr ppv)
        {
            if ((object)shellLink is ComObject comObj)
                comObj.FinalRelease();

            if (ppv != IntPtr.Zero)
                Marshal.Release(ppv);
        }

        [LibraryImport("ole32.dll")]
        private static partial int CoCreateInstance(in Guid rclsid, IntPtr pUnkOuter, uint dwClsContext, in Guid riid, out IntPtr ppv);

        [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("0000010c-0000-0000-C000-000000000046")]
        internal partial interface IPersist
        {
            void GetClassID(out Guid pClassID);
        }

        [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("0000010b-0000-0000-C000-000000000046")]
        internal partial interface IPersistFile : IPersist
        {
            [PreserveSig]
            int IsDirty();
            void Load(string pszFileName, uint dwMode);
            void Save(string? pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
            void SaveCompleted(string? pszFileName);
            void GetCurFile(out IntPtr ppszFileName);
        }

        [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("000214F9-0000-0000-C000-000000000046")]
        internal unsafe partial interface IShellLinkW
        {
            void GetPath(char* pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription(IntPtr pszName, int cchMaxName);
            void SetDescription(string pszName);
            void GetWorkingDirectory(IntPtr pszDir, int cchMaxPath);
            void SetWorkingDirectory(string pszDir);
            void GetArguments(IntPtr pszArgs, int cchMaxPath);
            void SetArguments(string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation(IntPtr pszIconPath, int cchIconPath, out int piIcon);
            void SetIconLocation(string pszIconPath, int iIcon);
            void SetRelativePath(string pszPathRel, uint dwReserved);
            void Resolve(IntPtr hwnd, uint fFlags);
            void SetPath(string pszFile);
        }
    }
}
