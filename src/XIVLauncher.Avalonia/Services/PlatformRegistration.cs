#nullable enable

using System;
using XIVLauncher.Services;
#if !WINDOWS
using XIVLauncher.Common.Unix.Compatibility;
using XIVLauncher.Platform.Unix;
#endif

namespace XIVLauncher.Avalonia.Services
{
    internal static class PlatformRegistration
    {
        public static IPlatformService CreatePlatformService()
        {
#if WINDOWS
            return new XIVLauncher.Platform.Windows.WindowsPlatformService();
#else
            if (OperatingSystem.IsLinux())
                return new UnixPlatformService(new LinuxProton());
            if (OperatingSystem.IsMacOS())
                return new UnixPlatformService(new MacWine());
            throw new PlatformNotSupportedException();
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
