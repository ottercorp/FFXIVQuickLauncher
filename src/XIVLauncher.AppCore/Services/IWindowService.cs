#nullable enable

using System.Threading.Tasks;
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

        Task<bool> ShowFirstTimeSetupAsync() => Task.FromResult(ShowFirstTimeSetup());

        Task ShowAdvancedSettingsAsync()
        {
            ShowAdvancedSettings();
            return Task.CompletedTask;
        }

        Task<GenericAddon?> ShowGenericAddonSetupAsync(GenericAddon? existing = null) =>
            Task.FromResult(ShowGenericAddonSetup(existing));

        Task ShowChangelogAsync(bool isUpdateNotice = false, string? text = null)
        {
            ShowChangelog(isUpdateNotice, text);
            return Task.CompletedTask;
        }
    }
}
