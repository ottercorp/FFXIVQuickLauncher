#nullable enable

using XIVLauncher.Common.Game;

namespace XIVLauncher.Services
{
    public interface IProgressWindowHandle
    {
        void Show();
        void Hide();
        void Close();
        void Activate();
    }

    public interface IIntegrityCheckProgressHandle : IProgressWindowHandle
    {
        void UpdateProgress(IntegrityCheck.IntegrityCheckProgress progress);
    }
}
