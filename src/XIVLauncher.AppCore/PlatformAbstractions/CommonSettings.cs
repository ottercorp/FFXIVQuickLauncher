using System.IO;
using XIVLauncher.Common;
using XIVLauncher.Common.Game.Patch.Acquisition;
using XIVLauncher.Common.PlatformAbstractions;

namespace XIVLauncher.PlatformAbstractions
{
    public class CommonSettings : ISettings
    {
        private static CommonSettings instance;

        public static CommonSettings Instance
        {
            get
            {
                instance ??= new CommonSettings();
                return instance;
            }
        }

        public string AcceptLanguage => LauncherAppState.Settings.AcceptLanguage;
        public ClientLanguage? ClientLanguage => LauncherAppState.Settings.Language;
        public bool? KeepPatches => LauncherAppState.Settings.KeepPatches;
        public DirectoryInfo PatchPath => LauncherAppState.Settings.PatchPath;
        public DirectoryInfo GamePath => LauncherAppState.Settings.GamePath;
        public AcquisitionMethod? PatchAcquisitionMethod => LauncherAppState.Settings.PatchAcquisitionMethod;
        public long SpeedLimitBytes => LauncherAppState.Settings.SpeedLimitBytes;
        public int DalamudInjectionDelayMs => (int)LauncherAppState.Settings.DalamudInjectionDelayMs;
    }
}