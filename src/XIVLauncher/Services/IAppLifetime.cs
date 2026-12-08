#nullable enable

namespace XIVLauncher.Services
{
    public interface IAppLifetime
    {
        void Exit(int exitCode = 0);
        void Shutdown();
        void RestartElevated(string? arguments = null);
    }
}
