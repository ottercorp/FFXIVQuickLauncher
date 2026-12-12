#nullable enable

using System;
using System.Threading;
using System.Threading.Tasks;
using XIVLauncher.Settings;

namespace XIVLauncher.Services;

public interface IWeGameLoginService
{
    Task<(string UserId, string Token)?> LoginAsync(ILauncherSettingsV3 settings,
        IFilePickerService picker, IDialogService dialog, IProgress<string> progress, CancellationToken cancellationToken);
}
