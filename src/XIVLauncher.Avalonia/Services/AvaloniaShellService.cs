#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using XIVLauncher.Services;

namespace XIVLauncher.Avalonia.Services
{
    public sealed class AvaloniaShellService : IShellService
    {
        public void OpenUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                throw new ArgumentException("URL must not be empty.", nameof(url));

            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }

        public void OpenFolder(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("Folder path must not be empty.", nameof(path));

            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }

        public void RevealFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("File path must not be empty.", nameof(filePath));

            if (OperatingSystem.IsMacOS())
            {
                Process.Start(new ProcessStartInfo("open") { ArgumentList = { "-R", filePath } });
                return;
            }

            if (!OperatingSystem.IsWindows())
            {
                OpenFolder(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
                return;
            }

            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{filePath}\"") { UseShellExecute = true });
        }
    }
}
