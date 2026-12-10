#nullable enable

using XIVLauncher.Services;

namespace XIVLauncher.Game
{
    internal static class ProblemCheck
    {
        public static void RunCheck(IDialogService? dialogService = null, IAppLifetime? appLifetime = null)
        {
            AppServices.Platform.RunProblemCheck(dialogService, appLifetime);
        }
    }
}
