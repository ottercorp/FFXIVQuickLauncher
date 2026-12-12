#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace XIVLauncher.Common.Unix.Compatibility;

public sealed class LinuxProton : UnixGameRuntime
{
    private string? proton;
    private string? installPath;
    private string? dataPath;

    public override string PathHint => "Proton 路径（目录或 proton 文件，留空自动下载并使用 CachyOS Proton）";

    public override async Task PrepareAsync(string? customPath, DirectoryInfo gameDirectory,
        Action<string> progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var root = Path.Combine(Paths.RoamingPath, "proton");
        var path = string.IsNullOrWhiteSpace(customPath)
            ? await CachyOsInstaller.EnsureInstalledAsync(root, progress, cancellationToken).ConfigureAwait(false)
            : Directory.Exists(customPath) ? Path.Combine(customPath, "proton") : customPath;

        proton = RequireExecutable(path);
        installPath = gameDirectory.FullName;
        dataPath = Directory.CreateDirectory(Path.Combine(root, "compatdata")).FullName;
    }

    protected override ProcessStartInfo CreateStartInfo(string executable)
    {
        var info = new ProcessStartInfo(proton ?? throw new InvalidOperationException("Proton 尚未初始化。"));
        var env = info.Environment;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var steam = Path.Combine(home, ".steam", "root");
        if (!Directory.Exists(steam))
            steam = Path.Combine(home, ".local", "share", "Steam");

        if (!env.TryGetValue("STEAM_COMPAT_CLIENT_INSTALL_PATH", out var client) || string.IsNullOrWhiteSpace(client))
            env["STEAM_COMPAT_CLIENT_INSTALL_PATH"] = steam;
        env["STEAM_COMPAT_DATA_PATH"] = dataPath;
        env["STEAM_COMPAT_INSTALL_PATH"] = installPath;
        env["STEAM_COMPAT_APP_ID"] = env["SteamAppId"] = env["SteamGameId"] = "0";
        // Standalone CN game. CachyOS can launch it without a running Steam client.
        env["UMU_ID"] = "umu-0";
        env["XL_WINEONLINUX"] = "true";
        info.Arguments = $"run \"{WindowsPath(executable)}\"";
        return info;
    }
}
