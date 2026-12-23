#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using XIVLauncher.Common.Unix.Compatibility;

namespace XIVLauncher.Common.Unix;

public static class UnixLauncherUpdater
{
    private const string LinuxArchive = "XIVLauncherCN-linux-x64.tar.gz";
    private const string MacImage = "XIVLauncherCN-macos-arm64.dmg";

    public static async Task<bool> RunAsync(string currentTag, bool preview, string[] args,
        Action<string> progress, CancellationToken token)
    {
        var mac = OperatingSystem.IsMacOS();
        if ((mac && RuntimeInformation.ProcessArchitecture != Architecture.Arm64) ||
            (!mac && (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64)))
            return false;

        var executable = Environment.ProcessPath!;
        var bin = new FileInfo(executable).Directory!;
        var root = mac ? bin.Parent!.Parent! : bin;
        if (root.Parent == null || Path.GetRelativePath(root.FullName, executable) != (mac ? "Contents/MacOS/XIVLauncherCN" : "XIVLauncherCN") ||
            (mac && (!root.Name.EndsWith(".app", StringComparison.Ordinal) || root.FullName.StartsWith("/Volumes/", StringComparison.Ordinal))))
            return false;

        var filename = mac ? MacImage : LinuxArchive;
        using var check = CancellationTokenSource.CreateLinkedTokenSource(token);
        check.CancelAfter(TimeSpan.FromSeconds(6));
        using var releases = await RuntimeArchive.GetReleaseAsync(LauncherRelease.Feed, check.Token).ConfigureAwait(false);
        var update = LauncherRelease.Select(releases.RootElement, currentTag, filename, preview);
        return update != null && await InstallAsync(root, update, currentTag, args, progress, token).ConfigureAwait(false);
    }

    internal static async Task<bool> InstallAsync(DirectoryInfo root, LauncherRelease update, string currentTag,
        string[] args, Action<string> progress, CancellationToken token)
    {
        var mac = OperatingSystem.IsMacOS();
        var bin = mac ? "Contents/MacOS" : ".";
        if (!mac)
            CheckLinuxDirectory(root);

        Log.Information("Updating XIVLauncherCN from {Current} to {Next}", currentTag, update.Tag);
        var work = Path.Combine(root.Parent!.FullName, ".xivlauncher-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var keepBackup = false;
        try
        {
            var archive = Path.Combine(work, mac ? MacImage : LinuxArchive);
            await RuntimeArchive.DownloadAsync("XIVLauncherCN " + update.Tag, update.Url, archive, update.Sha256,
                progress, token).ConfigureAwait(false);
            progress("正在安装 XIVLauncherCN " + update.Tag + "…");

            var staged = Path.Combine(work, mac ? "XIVLauncherCN.app" : "linux-x64");
            if (mac)
                await MacLauncherPackage.ExtractAsync(archive, root.FullName, staged, token).ConfigureAwait(false);
            else
                await RuntimeArchive.ExtractAsync(archive, work, 0, token, "linux-x64").ConfigureAwait(false);

            var stagedBin = Path.Combine(staged, bin);
            if (!File.Exists(Path.Combine(stagedBin, "XIVLauncherCN")) ||
                !File.Exists(Path.Combine(stagedBin, "FfxivArgLauncher", "FfxivArgLauncher.exe")) ||
                (!mac && !File.Exists(Path.Combine(stagedBin, "Resources", "launcher-files"))) ||
                File.ReadAllText(Path.Combine(stagedBin, "Resources", "launcher-release")).Trim() != update.Tag)
                throw new InvalidDataException("启动器更新包不完整或版本不匹配。");

            // Another instance may have updated while we were downloading.
            var installedBin = Path.Combine(root.FullName, bin);
            var marker = Path.Combine(installedBin, "Resources", "launcher-release");
            using var file = File.Open(marker, FileMode.Open, FileAccess.Read, FileShare.None);
            using var reader = new StreamReader(file);
            if (reader.ReadLine() != currentTag)
                return false;
            if (!mac)
                CheckLinuxDirectory(root);

            var start = new ProcessStartInfo(Path.Combine(installedBin, "XIVLauncherCN")) { WorkingDirectory = Environment.CurrentDirectory };
            foreach (var arg in args)
                start.ArgumentList.Add(arg);

            token.ThrowIfCancellationRequested();
            Exchange(root.FullName, staged);
            try
            {
                using var child = Process.Start(start) ?? throw new IOException("无法启动新版 XIVLauncherCN。");
                return true;
            }
            catch
            {
                // Never remove the previous installation if the rollback itself fails.
                keepBackup = true;
                Exchange(root.FullName, staged);
                keepBackup = false;
                throw;
            }
        }
        finally
        {
            if (keepBackup)
                Log.Error("Previous launcher retained in {Work}", work);
            else
            {
                try { Directory.Delete(work, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warning(ex, "Could not remove update staging directory {Work}", work);
                }
            }
        }
    }

    private static void CheckLinuxDirectory(DirectoryInfo root)
    {
        var managed = File.ReadLines(Path.Combine(root.FullName, "Resources", "launcher-files")).ToHashSet(StringComparer.Ordinal);
        if (root.EnumerateFileSystemInfos("*", SearchOption.AllDirectories).Any(entry =>
            entry.LinkTarget != null || !managed.Contains(Path.GetRelativePath(root.FullName, entry.FullName))))
            throw new IOException("启动器目录包含额外文件，已跳过自动更新，请将启动器解压到独立目录。");
    }

    // Both packages are staged on the installation volume. The live path always names a complete tree.
    private static void Exchange(string first, string second)
    {
        const int atFdcwd = -100;
        const uint swap = 2; // RENAME_SWAP on macOS, RENAME_EXCHANGE on Linux
        var result = OperatingSystem.IsMacOS()
            ? renamex_np(first, second, swap)
            : renameat2(atFdcwd, first, atFdcwd, second, swap);
        if (result != 0)
            throw new IOException("无法替换启动器目录。", new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError()));
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int renameat2(int oldDir, string oldPath, int newDir, string newPath, uint flags);

    [DllImport("/usr/lib/libSystem.B.dylib", SetLastError = true)]
    private static extern int renamex_np(string oldPath, string newPath, uint flags);
}
