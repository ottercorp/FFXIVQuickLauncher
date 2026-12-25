using System;
using System.Diagnostics;
using System.Linq;
using Serilog;
using XIVLauncher.Common;
using XIVLauncher.Common.Dalamud;
using XIVLauncher.Common.Game.Patch.Acquisition;
using XIVLauncher.Common.Game.Patch.Acquisition.Aria;
using XIVLauncher.Settings;

namespace XIVLauncher.Services
{
    public static class SettingsMigrator
    {
        public const int CurrentVersionLevel = 2;

        public static void ApplyDefaults(ILauncherSettingsV3 settings)
        {
            if (settings == null)
                throw new ArgumentNullException(nameof(settings));

            // Set the default patch acquisition method
            settings.PatchAcquisitionMethod ??=
                EnvironmentSettings.IsWine || AppServices.Platform.GameRuntime != null ? AcquisitionMethod.NetDownloader : AcquisitionMethod.Aria;

            if (settings.PatchAcquisitionMethod == AcquisitionMethod.Aria && !AriaHttpPatchAcquisition.IsAvailable())
                settings.PatchAcquisitionMethod = AcquisitionMethod.NetDownloader;

            // Set the default Dalamud injection method
            settings.InGameAddonLoadMethod ??= EnvironmentSettings.IsWine
                ? DalamudLoadMethod.DllInject
                : DalamudLoadMethod.EntryPoint;

            // Clean up invalid addons
            if (settings.AddonList != null)
                settings.AddonList = settings.AddonList.Where(x => !string.IsNullOrEmpty(x.Addon.Path)).ToList();

            settings.AskBeforePatchInstall ??= true;
            settings.DpiAwareness ??= DpiAwareness.Unaware;
            settings.TreatNonZeroExitCodeAsFailure ??= false;
            settings.ExitLauncherAfterGameExit ??= true;

            settings.IsFt = false;
            settings.UniqueIdCacheEnabled = false;
            settings.EnableBeta ??= false;
            settings.AutoStartSteam ??= false;
            settings.ForceNorthAmerica ??= false;

            var versionLevel = settings.VersionUpgradeLevel.GetValueOrDefault(0);

            while (versionLevel < CurrentVersionLevel)
            {
                switch (versionLevel)
                {
                    case 0:
                        // Check for RTSS & Special K injectors
                        try
                        {
                            var processes = Process.GetProcesses();
                            try
                            {
                                var hasRtss = processes.Any(x =>
                                    x.ProcessName.ToLowerInvariant().Contains("rtss") ||
                                    x.ProcessName.ToLowerInvariant().Contains("skifsvc64"));

                                if (hasRtss)
                                {
                                    settings.DalamudInjectionDelayMs = 4000;
                                    Log.Information("RTSS/SpecialK detected, setting delay");
                                }
                            }
                            finally
                            {
                                foreach (var process in processes)
                                    process.Dispose();
                            }
                        }
                        catch (Exception ex)
                        {
                            Log.Error(ex, "Could not check for RTSS/SpecialK");
                        }

                        break;

                    // 5.12.2022: Bad main window placement when using auto-launch
                    case 1:
                        settings.MainWindowPlacement = null;
                        break;

                    default:
                        throw new ArgumentOutOfRangeException(nameof(versionLevel), versionLevel, "Unknown settings version upgrade level.");
                }

                versionLevel++;
            }

            settings.VersionUpgradeLevel = versionLevel;
        }
    }
}
