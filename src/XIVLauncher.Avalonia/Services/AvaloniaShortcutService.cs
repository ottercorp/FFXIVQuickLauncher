#nullable enable

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using XIVLauncher.Services;

namespace XIVLauncher.Avalonia.Services
{
    /// <summary>
    /// Windows Shell shortcut service implemented via pure C# COM interop (<see cref="IShellLinkW"/> + <see cref="IPersistFile"/>),
    /// avoiding any IWshRuntimeLibrary COMReference.
    /// </summary>
    public sealed class AvaloniaShortcutService : IShortcutService
    {
        private const int SW_SHOWNORMAL = 1;
        private const int STGM_READ = 0;
        private const int MAX_PATH = 260;

        public void CreateDesktopShortcut(
            string shortcutName,
            string targetPath,
            string? arguments = null,
            string? description = null,
            string? iconPath = null,
            string? workingDirectory = null)
        {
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

            var shellLink = (IShellLinkW)(object)new ShellLink();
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
                Marshal.FinalReleaseComObject(shellLink);
            }
        }

        public string? GetShortcutTarget(string shortcutPath)
        {
            if (string.IsNullOrWhiteSpace(shortcutPath) || !File.Exists(shortcutPath))
                return null;

            var shellLink = (IShellLinkW)(object)new ShellLink();
            try
            {
                var persistFile = (IPersistFile)shellLink;
                persistFile.Load(shortcutPath, STGM_READ);

                var buffer = new StringBuilder(MAX_PATH);
                shellLink.GetPath(buffer, buffer.Capacity, IntPtr.Zero, 0);
                var result = buffer.ToString();
                return string.IsNullOrEmpty(result) ? null : result;
            }
            finally
            {
                Marshal.FinalReleaseComObject(shellLink);
            }
        }

        [ComImport]
        [Guid("00021401-0000-0000-C000-000000000046")]
        [ClassInterface(ClassInterfaceType.None)]
        private class ShellLink
        {
        }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
            void Resolve(IntPtr hwnd, uint fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }
    }
}
