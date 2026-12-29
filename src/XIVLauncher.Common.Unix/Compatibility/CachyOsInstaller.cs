#nullable enable
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace XIVLauncher.Common.Unix.Compatibility;

internal static class CachyOsInstaller
{
    private const string Latest = "https://api.github.com/repos/CachyOS/proton-cachyos/releases/latest";
    private const string Downloads = "https://github.com/CachyOS/proton-cachyos/releases/download/";

    internal static string ArchitectureName => RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x86_64",
            Architecture.Arm64 => "arm64",
            _ => throw new PlatformNotSupportedException("当前架构没有可用的 CachyOS Proton，请指定自定义路径。")
        };

    public static async Task<string> EnsureInstalledAsync(string root, Action<string> progress, CancellationToken token)
    {
        var arch = ArchitectureName;
        var destination = Path.Combine(root, "cachyos-" + arch);
        var proton = Path.Combine(destination, "proton");
        if (File.Exists(proton))
            return proton;

        progress("正在获取 CachyOS Proton 版本…");
        using var json = await RuntimeArchive.GetReleaseAsync(Latest, token).ConfigureAwait(false);
        var (url, hash) = SelectAsset(json.RootElement, arch);

        // Download and extract alongside the destination. Only publish a complete installation.
        var staging = Directory.CreateDirectory(Path.Combine(root, ".install-" + Guid.NewGuid().ToString())).FullName;
        try
        {
            var archive = Path.Combine(staging, "proton.tar.xz");
            await RuntimeArchive.DownloadAsync("CachyOS Proton", url, archive, hash, progress, token).ConfigureAwait(false);
            progress("正在解压 CachyOS Proton…");
            var unpacked = Directory.CreateDirectory(Path.Combine(staging, "unpacked")).FullName;
            await RuntimeArchive.ExtractAsync(archive, unpacked, 1, token).ConfigureAwait(false);
            if (!File.Exists(Path.Combine(unpacked, "proton")))
                throw new InvalidDataException("CachyOS Proton 解压失败，请检查 tar、xz 和磁盘空间。");

            token.ThrowIfCancellationRequested();
            try
            {
                Directory.Move(unpacked, destination);
            }
            catch (IOException) when (File.Exists(proton))
            {
                // Another launcher finished the same installation first.
            }
            return proton;
        }
        finally
        {
            Directory.Delete(staging, recursive: true);
        }
    }

    internal static (string Url, string Hash) SelectAsset(JsonElement release, string arch)
    {
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString();
            if (name == null || !name.StartsWith("proton-cachyos-", StringComparison.Ordinal)
                || !name.EndsWith("-" + arch + ".tar.xz", StringComparison.Ordinal))
                continue;

            var url = asset.GetProperty("browser_download_url").GetString();
            var digest = asset.TryGetProperty("digest", out var value) ? value.GetString() : null;
            if (url?.StartsWith(Downloads, StringComparison.OrdinalIgnoreCase) != true
                || digest?.StartsWith("sha256:", StringComparison.Ordinal) != true || digest.Length != 71)
                throw new InvalidDataException("CachyOS Proton 发布信息缺少有效的下载地址或 SHA-256。");
            return (url, digest[7..]);
        }
        throw new InvalidDataException($"最新版本未提供 {arch} 的 CachyOS Proton 安装包。");
    }
}
