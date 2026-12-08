#nullable enable

namespace XIVLauncher.Services
{
    public interface IShellService
    {
        void OpenUrl(string url);
        void OpenFolder(string path);
        void RevealFile(string filePath);
    }
}
