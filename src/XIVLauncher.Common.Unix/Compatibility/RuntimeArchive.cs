#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace XIVLauncher.Common.Unix.Compatibility;

internal static class RuntimeArchive
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(30) };

    public static async Task<JsonDocument> GetReleaseAsync(string url, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("XIVLauncherCN/1.0");
        using var release = await Client.SendAsync(request, token).ConfigureAwait(false);
        release.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await release.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
    }

    public static async Task ExtractAsync(string archive, string unpacked, int strip, CancellationToken token, params string[] members)
    {
        var info = new ProcessStartInfo(OperatingSystem.IsMacOS() ? "/usr/bin/tar" : "tar")
        {
            UseShellExecute = false,
            ArgumentList = { "-xf", archive, "-C", unpacked, $"--strip-components={strip}" }
        };
        foreach (var member in members)
            info.ArgumentList.Add(member);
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
        if (tar.ExitCode != 0)
            throw new InvalidDataException($"解压 {Path.GetFileName(archive)} 失败，请检查 tar、xz 和磁盘空间。");
    }

    public static async Task DownloadAsync(string name, string url, string path, string expected, Action<string> progress, CancellationToken token)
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
                progress($"正在下载 {name}… {mib} MiB");
                lastMiB = mib;
            }
        }
        if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"{name} 文件校验失败，已取消安装。");
    }
}
