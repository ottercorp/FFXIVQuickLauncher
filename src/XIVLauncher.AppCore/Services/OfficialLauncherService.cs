#nullable enable

using System;
using System.Threading;
using System.Threading.Tasks;
using CheapLoc;
using XIVLauncher.Common;
using XIVLauncher.Common.Util;

namespace XIVLauncher.Services
{
    public sealed class OfficialLauncherService
    {
        private readonly IDialogService? _dialogService;
        private readonly IAppLifetime? _appLifetime;

        public OfficialLauncherService(IDialogService? dialogService = null, IAppLifetime? appLifetime = null)
        {
            _dialogService = dialogService;
            _appLifetime = appLifetime;
        }

        private IDialogService DialogService => _dialogService ?? AppServices.Dialog;
        private IAppLifetime AppLifetime => _appLifetime ?? AppServices.Lifetime;

        public async Task StartOfficialLauncherAsync(CancellationToken cancellationToken = default)
        {
            var gamePath = LauncherAppState.Settings?.GamePath;
            if (gamePath == null || !GameHelpers.GetOfficialLauncherPath(gamePath).Exists)
            {
                await DialogService.ShowAsync(
                    Loc.Localize("RunOfficialLauncherNotPresentError", "You don't have a game installation set up. XIVLauncher can't start the official launcher."),
                    "Error",
                    DialogButtons.OK,
                    DialogIcon.Error).ConfigureAwait(false);
                return;
            }

            var confirmRequest = DialogBuilder
                .NewFrom(Loc.Localize("RunOfficialLauncherConfirmSteam", "Do you have your game account associated with a Steam account? If so, Steam must be installed to continue."))
                .WithIcon(DialogIcon.Question)
                .WithButtons(DialogButtons.YesNoCancel)
                .Build();

            var isFreeTrial = LauncherAppState.Settings?.IsFt.GetValueOrDefault(false) ?? false;

            switch (await DialogService.ShowAsync(confirmRequest).ConfigureAwait(false))
            {
                case DialogResult.Yes:
                    var steam = LauncherAppState.Steam;

                    try
                    {
                        if (!steam.IsValid)
                        {
                            steam.Initialize(isFreeTrial ? Constants.STEAM_FT_APP_ID : Constants.STEAM_APP_ID);
                        }

                        await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);

                        GameHelpers.StartOfficialLauncher(gamePath, true, isFreeTrial);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    catch (Exception)
                    {
                        await DialogService.ShowAsync(
                            Loc.Localize("RunOfficialLauncherSteamError", "Steam couldn't be loaded. Please start the game directly via Steam."),
                            "Error",
                            DialogButtons.OK,
                            DialogIcon.Error).ConfigureAwait(false);
                        return;
                    }

                    break;

                case DialogResult.No:
                    GameHelpers.StartOfficialLauncher(gamePath, false, isFreeTrial);
                    break;

                case DialogResult.Cancel:
                default:
                    return;
            }

            AppLifetime.Exit(0);
        }
    }
}
