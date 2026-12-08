#nullable enable

using XIVLauncher.Accounts;
using XIVLauncher.Common.Dalamud;
using XIVLauncher.Common.Windows;
using XIVLauncher.PlatformAbstractions;
using XIVLauncher.Settings;

namespace XIVLauncher
{
    /// <summary>
    /// Shared runtime application state accessible by both UI-agnostic AppCore
    /// and platform UI shells (WPF, Avalonia).
    /// </summary>
    public static class LauncherAppState
    {
        public const string REPO_URL = "https://github.com/ottercorp/FFXIVQuickLauncher";

        public static ILauncherSettingsV3? Settings { get; set; }

        public static AccountManager? AccountManager { get; set; }

        public static DalamudUpdater? DalamudUpdater { get; set; }

        public static WindowsSteam? Steam { get; set; }

        public static CommonUniqueIdCache? UniqueIdCache { get; set; }

        public static bool GlobalIsDisableAutologin { get; set; }

        public static byte[]? GlobalSteamTicket { get; set; }

        /// <summary>
        /// When true, prevents launching the real FFXIV game executable during login/launch flows.
        /// Used for safe UI verification without spawning the game process.
        /// </summary>
        public static bool DryRunSkipGameLaunch { get; set; }
    }
}
