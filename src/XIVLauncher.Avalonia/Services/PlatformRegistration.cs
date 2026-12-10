#nullable enable

using XIVLauncher.Services;

namespace XIVLauncher.Avalonia.Services
{
    internal static class PlatformRegistration
    {
        public static IPlatformService CreatePlatformService()
        {
#if WINDOWS
            return new XIVLauncher.Platform.Windows.WindowsPlatformService();
#else
            return new DefaultPlatformService();
#endif
        }

        public static IShortcutService CreateShortcutService()
        {
#if WINDOWS
            return new XIVLauncher.Platform.Windows.WindowsShortcutService();
#else
            return new NullShortcutService();
#endif
        }
    }
}
