#nullable enable
using System;
using System.Collections.Generic;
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

    protected override string PrefixRoot => Path.Combine(Paths.RoamingPath, "proton", "compatdata");
    public override string PrefixPath => Path.Combine(PrefixRoot, "pfx");

    private static string ResolveProton(string? customPath)
        => string.IsNullOrWhiteSpace(customPath)
            ? Path.Combine(Paths.RoamingPath, "proton", "cachyos-" + CachyOsInstaller.ArchitectureName, "proton")
            : Directory.Exists(customPath) ? Path.Combine(customPath, "proton") : customPath;

    internal override ProcessStartInfo CreateServerWaitInfo(string? customPath)
    {
        var path = RequireExecutable(ResolveProton(customPath));
        var root = Path.GetDirectoryName(path)!;
        var bin = Path.Combine(root, "files", "bin");
        if (!Directory.Exists(bin))
            bin = Path.Combine(root, "dist", "bin");
        return ServerWaitInfo(new ProcessStartInfo(), bin);
    }

    protected override ProcessStartInfo UtilityStartInfo(string exe, string? customPath, DirectoryInfo game)
    {
        var tool = new LinuxProton
        {
            proton = RequireExecutable(ResolveProton(customPath)),
            installPath = game.FullName,
            dataPath = PrefixRoot
        };
        return tool.CreateToolStartInfo(new[] { "run", exe == "regedit.exe" ? @"C:\windows\regedit.exe" : @"C:\windows\system32\winecfg.exe" });
    }

    internal void ConfigureForTest(string protonPath, string gameInstallPath, string compatDataPath)
    {
        proton = protonPath;
        installPath = gameInstallPath;
        dataPath = compatDataPath;
    }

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
        dataPath = Directory.CreateDirectory(PrefixRoot).FullName;

        var prefix = Path.Combine(dataPath, "pfx");
        await WineFontFallback.EnsureAsync(
            prefix,
            CreateRegExeStartInfo,
            progress,
            cancellationToken,
            ensureCjkFallback: !HasBundledCjkFonts(proton)).ConfigureAwait(false);
    }

    private static bool HasBundledCjkFonts(string protonPath)
    {
        var root = Path.GetDirectoryName(protonPath);
        if (string.IsNullOrEmpty(root))
            return false;

        var fontsDir = Path.Combine(root, "files", "share", "fonts");
        if (!Directory.Exists(fontsDir))
            return false;

        return File.Exists(Path.Combine(fontsDir, "simsun.ttc"))
               || File.Exists(Path.Combine(fontsDir, "msyh.ttf"))
               || File.Exists(Path.Combine(fontsDir, "msgothic.ttc"));
    }

    protected override ProcessStartInfo CreateBaseStartInfo()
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
        if (!env.ContainsKey("DOTNET_EnableWriteXorExecute"))
            env["DOTNET_EnableWriteXorExecute"] = "0";
        env["XL_WINEONLINUX"] = "true";
        return info;
    }

    protected override IReadOnlyList<string> CreateExecutableArguments(string executable)
        => new[] { "run", WindowsPath(executable) };

    protected override string FormatExecutableArguments(string executable)
        => $"run \"{WindowsPath(executable)}\"";

    protected internal override ProcessStartInfo CreateRegExeStartInfo(IReadOnlyList<string> arguments)
    {
        var regArgs = new List<string>(arguments.Count + 2) { "run", @"C:\windows\system32\reg.exe" };
        regArgs.AddRange(arguments);
        return CreateToolStartInfo(regArgs);
    }
}
