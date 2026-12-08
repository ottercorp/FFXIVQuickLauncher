#nullable enable

namespace XIVLauncher.Services
{
    public interface IShortcutService
    {
        void CreateDesktopShortcut(
            string shortcutName,
            string targetPath,
            string? arguments = null,
            string? description = null,
            string? iconPath = null,
            string? workingDirectory = null);

        string? GetShortcutTarget(string shortcutPath);
    }
}
