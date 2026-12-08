#nullable enable

using System;
using System.IO;
using IWshRuntimeLibrary;

namespace XIVLauncher.Services.Wpf
{
    public sealed class WpfShortcutService : IShortcutService
    {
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

            var shell = new WshShell();
            var shortcut = (IWshShortcut)shell.CreateShortcut(shortcutPath);
            shortcut.TargetPath = targetPath;
            shortcut.WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory)
                ? Path.GetDirectoryName(targetPath) ?? string.Empty
                : workingDirectory;
            shortcut.WindowStyle = 1;

            if (!string.IsNullOrEmpty(arguments))
                shortcut.Arguments = arguments;

            if (!string.IsNullOrEmpty(description))
                shortcut.Description = description;

            shortcut.IconLocation = string.IsNullOrWhiteSpace(iconPath) ? targetPath : iconPath;
            shortcut.Save();
        }

        public string? GetShortcutTarget(string shortcutPath)
        {
            if (string.IsNullOrWhiteSpace(shortcutPath))
                return null;

            var shell = new WshShell();
            var shortcut = (IWshShortcut)shell.CreateShortcut(shortcutPath);
            return shortcut.TargetPath;
        }
    }
}
