#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using XIVLauncher.Common.PlatformAbstractions;

namespace XIVLauncher.Common.Unix.Compatibility;

public abstract partial class UnixGameRuntime : IUnixRuntimeTools
{
    protected abstract string PrefixRoot { get; }
    public virtual string PrefixPath => PrefixRoot;
    protected abstract ProcessStartInfo UtilityStartInfo(string exe, string? customPath, DirectoryInfo game);

    public async Task RunUtilityAsync(WineUtility utility, string? customPath, DirectoryInfo game)
    {
        RequireDirectory(PrefixPath);
        var exe = utility switch
        {
            WineUtility.Winecfg => "winecfg.exe",
            WineUtility.Regedit => "regedit.exe",
            _ => throw new ArgumentOutOfRangeException(nameof(utility))
        };
        using var process = Process.Start(UtilityStartInfo(exe, customPath, game))
            ?? throw new IOException($"无法启动 {exe}");
        await process.WaitForExitAsync().ConfigureAwait(false);
        if (process.ExitCode != 0)
            throw new IOException($"{exe} 退出码 {process.ExitCode}");
    }

    internal abstract ProcessStartInfo CreateServerWaitInfo(string? customPath);

    protected ProcessStartInfo ServerWaitInfo(ProcessStartInfo info, string directory)
    {
        var server = Path.Combine(directory, "wineserver");
        info.FileName = RequireExecutable(File.Exists(server) ? server : Path.Combine(directory, "wineserver64"));
        info.Environment["WINEPREFIX"] = PrefixPath;
        info.ArgumentList.Add("-w");
        return info;
    }

    public async Task<bool> WaitForPrefixIdleAsync(string? customPath)
    {
        RequireDirectory(PrefixPath);
        // Wait for this prefix's server to drain after winecfg exits. Only the
        // short-lived waiter is stopped on timeout, never the running server.
        var info = CreateServerWaitInfo(customPath);
        try
        {
            var result = await WineFontFallback.RunProcessAsync(info, TimeSpan.FromSeconds(8), CancellationToken.None)
                .ConfigureAwait(false);
            if (result.ExitCode != 0)
                throw new IOException($"无法检查 Wine Prefix 状态 (wineserver -w, {result.ExitCode})");
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    public string BackupPrefix()
    {
        // Keep Proton's metadata and pfx together. Never recursively delete a prefix.
        RequireDirectory(PrefixPath);
        return MoveToBackup(PrefixRoot);
    }

    internal static string MoveToBackup(string root)
    {
        RequireDirectory(root);
        var backup = $"{root}.backup-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";
        Directory.Move(root, backup);
        return backup;
    }

    private static void RequireDirectory(string path)
    {
        var directory = new DirectoryInfo(path);
        if (!directory.Exists)
            throw new DirectoryNotFoundException($"目录不存在：{path}");
        if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"不能操作符号链接：{path}");
    }

    public async Task ClearShaderCacheAsync()
    {
        if (!OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException();
        var info = new ProcessStartInfo("/usr/bin/getconf");
        info.ArgumentList.Add("DARWIN_USER_CACHE_DIR");
        var result = await WineFontFallback.RunProcessAsync(info, TimeSpan.FromSeconds(5), CancellationToken.None)
            .ConfigureAwait(false);
        var root = result.StandardOutput.Trim();
        if (result.ExitCode != 0 || !Path.IsPathFullyQualified(root) || Path.GetFullPath(root) == "/")
            throw new IOException("无法定位 macOS 用户缓存目录");
        ClearDxmtCache(root);
    }

    internal static void ClearDxmtCache(string root)
    {
        RequireDirectory(root);
        var dxmt = Path.Combine(root, "dxmt");
        if (!Directory.Exists(dxmt))
            return;
        RequireDirectory(dxmt);
        var cache = Path.Combine(dxmt, "ffxiv_dx11.exe");
        if (!Directory.Exists(cache))
            return;
        RequireDirectory(cache);
        Directory.Delete(cache, recursive: true);
    }
}
