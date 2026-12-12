#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace XIVLauncher.Common.Unix.Compatibility;

internal static class CachyOsInstaller
{
    private const string Latest = "https://api.github.com/repos/CachyOS/proton-cachyos/releases/latest";
    private const string Downloads = "https://github.com/CachyOS/proton-cachyos/releases/download/";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(30) };

    public static async Task<string> EnsureInstalledAsync(string root, Action<string> progress, CancellationToken token)
    {
        var arch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x86_64",
            Architecture.Arm64 => "arm64",
            _ => throw new PlatformNotSupportedException("当前架构没有可用的 CachyOS Proton，请指定自定义路径。")
        };
        var destination = Path.Combine(root, "cachyos-" + arch);
        var proton = Path.Combine(destination, "proton");
        if (File.Exists(proton))
            return proton;

        progress("正在获取 CachyOS Proton 版本…");
        using var request = new HttpRequestMessage(HttpMethod.Get, Latest);
        request.Headers.UserAgent.ParseAdd("XIVLauncherCN/1.0");
        using var release = await Client.SendAsync(request, token).ConfigureAwait(false);
        release.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await release.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
        var (url, hash) = SelectAsset(json.RootElement, arch);

        // Download and extract alongside the destination. Only publish a complete installation.
        var staging = Directory.CreateDirectory(Path.Combine(root, ".install-" + Guid.NewGuid().ToString())).FullName;
        try
        {
            var archive = Path.Combine(staging, "proton.tar.xz");
            await DownloadAsync(url, archive, hash, progress, token).ConfigureAwait(false);
            progress("正在解压 CachyOS Proton…");
            var unpacked = Directory.CreateDirectory(Path.Combine(staging, "unpacked")).FullName;
            var info = new ProcessStartInfo("tar")
            {
                UseShellExecute = false,
                ArgumentList = { "-xf", archive, "--strip-components=1", "-C", unpacked }
            };
            using var tar = Process.Start(info) ?? throw new IOException("无法启动 tar。");
            try
            {
                await tar.WaitForExitAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                if (!tar.HasExited)
                    tar.Kill(entireProcessTree: true);
                await tar.WaitForExitAsync().ConfigureAwait(false);
                throw;
            }
            if (tar.ExitCode != 0 || !File.Exists(Path.Combine(unpacked, "proton")))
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

    private static async Task DownloadAsync(string url, string path, string expected, Action<string> progress, CancellationToken token)
    {
        using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        var lastMiB = -1L;
        int read;
        while ((read = await input.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
        {
            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
            var mib = output.Position / (1024 * 1024);
            if (mib != lastMiB)
            {
                progress($"正在下载 CachyOS Proton… {mib} MiB");
                lastMiB = mib;
            }
        }
        if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("CachyOS Proton 文件校验失败，已取消安装。");
    }
}
