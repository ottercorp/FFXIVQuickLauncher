#nullable enable
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace XIVLauncher.Common.Unix.Compatibility;

internal static class MacWineInstaller
{
    // 11.0_1 在 macOS 27 上独立启动时所有子进程都会静默退出（Sikarugir-App/Sikarugir#295），改用可正常工作的 10.0_8。
    internal const string Engine = "WS12WineSikarugir10.0_8";
    private const string EngineUrl = "https://github.com/Sikarugir-App/Engines/releases/download/v1.0/" + Engine + ".tar.xz";
    private const string EngineHash = "2a6bcf2a3bf13cddf825599b6bc1e3659cbf71e1282c6d77141a92f6ac8d4c68";
    private const string TemplateRelease = "https://api.github.com/repos/Sikarugir-App/Template/releases/latest";
    private const string TemplateDownloads = "https://github.com/Sikarugir-App/Template/releases/download/";

    public static async Task<string> EnsureInstalledAsync(Action<string> progress, CancellationToken token)
    {
        var root = Path.Combine(Paths.RoamingPath, "wine");
        var destination = Path.Combine(root, Engine);
        var wine = Path.Combine(destination, "bin", "wine");
        if (File.Exists(wine))
            return wine;

        if (OperatingSystem.IsMacOS() && !OperatingSystem.IsMacOSVersionAtLeast(14, 6))
            throw new PlatformNotSupportedException("内置 Wine 运行环境需要 macOS 14.6 或更高版本，也可以在游戏设置中指定自己的 Wine。");

        progress("正在获取 macOS 游戏运行环境…");
        var template = await GetTemplateAsync(token).ConfigureAwait(false);
        var staging = Directory.CreateDirectory(Path.Combine(root, ".install-" + Guid.NewGuid().ToString())).FullName;
        try
        {
            var engineArchive = Path.Combine(staging, "wine.tar.xz");
            var templateArchive = Path.Combine(staging, "template.tar.xz");
            await RuntimeArchive.DownloadAsync("Wine", EngineUrl, engineArchive, EngineHash, progress, token).ConfigureAwait(false);
            await RuntimeArchive.DownloadAsync("DXMT 和运行库", template.Url, templateArchive, template.Hash, progress, token).ConfigureAwait(false);

            progress("正在安装 Wine 和 DXMT…");
            var unpacked = Directory.CreateDirectory(Path.Combine(staging, "unpacked")).FullName;
            await RuntimeArchive.ExtractAsync(engineArchive, unpacked, 1, token).ConfigureAwait(false);

            // Only extract runtime libraries and the Metal renderer, never the wrapper application.
            var contents = template.Name + ".app/Contents";
            await RuntimeArchive.ExtractAsync(templateArchive, unpacked, 2, token,
                contents + "/Frameworks", contents + "/SharedSupport/renderer/dxmt").ConfigureAwait(false);
            InstallDxmt(unpacked);
            if (!File.Exists(Path.Combine(unpacked, "bin", "wine")) ||
                !File.Exists(Path.Combine(unpacked, "bin", "wineserver")) ||
                !File.Exists(Path.Combine(unpacked, "Frameworks", "libinotify.0.dylib")))
                throw new InvalidDataException("macOS Wine 运行环境不完整。");

            token.ThrowIfCancellationRequested();
            try
            {
                Directory.Move(unpacked, destination);
            }
            catch (IOException) when (File.Exists(wine))
            {
                // Another instance published the same runtime.
            }
            return wine;
        }
        finally
        {
            Directory.Delete(staging, recursive: true);
        }
    }

    // The template project replaces its release asset in place. Resolve it only on first install.
    private static async Task<(string Name, string Url, string Hash)> GetTemplateAsync(CancellationToken token)
    {
        using var release = await RuntimeArchive.GetReleaseAsync(TemplateRelease, token).ConfigureAwait(false);
        foreach (var asset in release.RootElement.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString();
            if (name == null || !name.StartsWith("Template-", StringComparison.Ordinal) ||
                !name.EndsWith(".tar.xz", StringComparison.Ordinal) || !Version.TryParse(name[9..^7], out _))
                continue;

            var url = asset.GetProperty("browser_download_url").GetString();
            var digest = asset.TryGetProperty("digest", out var value) ? value.GetString() : null;
            if (url?.StartsWith(TemplateDownloads, StringComparison.OrdinalIgnoreCase) == true &&
                digest?.StartsWith("sha256:", StringComparison.Ordinal) == true && digest.Length == 71)
                return (name[..^7], url, digest[7..]);
        }
        throw new InvalidDataException("未找到可校验的 Sikarugir 运行库。请在游戏设置中指定 Wine 路径。");
    }

    private static void InstallDxmt(string root)
    {
        // These are Wine builtins. Wine populates system32 itself when initializing the prefix.
        var source = Path.Combine(root, "SharedSupport", "renderer", "dxmt", "wine");
        var target = Path.Combine(root, "lib", "wine");
        foreach (var file in new[] { "x86_64-unix/winemetal.so", "x86_64-windows/winemetal.dll",
                     "x86_64-windows/dxgi.dll", "x86_64-windows/d3d11.dll", "x86_64-windows/d3d10core.dll" })
            File.Move(Path.Combine(source, file), Path.Combine(target, file), overwrite: true);
    }
}
