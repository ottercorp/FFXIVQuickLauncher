#nullable enable

using XIVLauncher.Common.Addon.Implementations;
using XIVLauncher.Common.Game.Patch;

namespace XIVLauncher.Services
{
    public interface IWindowService
    {
        bool ShowFirstTimeSetup();
        void ShowAdvancedSettings();
        GenericAddon? ShowGenericAddonSetup(GenericAddon? existing = null);
        void ShowChangelog(bool isUpdateNotice = false, string? text = null);
        IProgressWindowHandle CreateGameRepairProgress(PatchVerifier verify);
        IProgressWindowHandle CreatePatchDownloadProgress(PatchManager patcher);
        IIntegrityCheckProgressHandle CreateIntegrityCheckProgress();
    }
}
