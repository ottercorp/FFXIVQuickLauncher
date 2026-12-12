#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace XIVLauncher.Common.Unix.Compatibility;

public sealed class MacWine : UnixGameRuntime
{
    private string? wine;
    private string? prefix;

    public override string PathHint => "Wine 路径（可选 XIV on Mac.app、Wine 目录或 wine64 文件，留空自动查找）";

    public override Task PrepareAsync(string? customPath, DirectoryInfo gameDirectory,
        Action<string> progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.IsNullOrWhiteSpace(customPath))
        {
            wine = RequireExecutable(FindWine(customPath) ?? customPath);
        }
        else
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            wine = FindWine(Path.Combine(AppContext.BaseDirectory, "..", "Resources", "wine"))
                ?? FindWine(Path.Combine(AppContext.BaseDirectory, "wine"))
                ?? FindWine("/Applications/XIV on Mac.app")
                ?? FindWine(Path.Combine(home, "Applications", "XIV on Mac.app"))
                ?? throw new FileNotFoundException("未找到 Wine。请安装 XIV on Mac，或在游戏设置中指定 Wine 路径。");
            RequireExecutable(wine);
        }

        prefix = Directory.CreateDirectory(Path.Combine(Paths.RoamingPath, "wineprefix")).FullName;
        return Task.CompletedTask;
    }

    private static string? FindWine(string path)
    {
        if (File.Exists(path))
            return path;

        foreach (var bin in new[] { "Contents/Resources/wine/bin", "bin", "" })
        foreach (var name in new[] { "wine64", "wine" })
        {
            var file = Path.Combine(path, bin, name);
            if (File.Exists(file))
                return Path.GetFullPath(file);
        }
        return null;
    }

    protected override ProcessStartInfo CreateStartInfo(string executable)
    {
        var info = new ProcessStartInfo(wine ?? throw new InvalidOperationException("Wine 尚未初始化。"));
        var env = info.Environment;
        var dllPath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(wine)!, "..", "lib", "wine"));
        if (Directory.Exists(dllPath))
            env["WINEDLLPATH"] = dllPath;

        // Match XIV on Mac's Wine.swift, keeping the CN prefix separate from its installation.
        env["WINEPREFIX"] = prefix;
        env["WINEMSYNC"] = "1";
        env["DXMT_ENABLE_NVEXT"] = "1";
        env["DXMT_METALFX_SPATIAL_SWAPCHAIN"] = "0";
        env["MVK_CONFIG_LOG_LEVEL"] = "mvk_error";
        env["DOTNET_EnableWriteXorExecute"] = "0";
        env["LANG"] = "en_US";
        env["XL_WINEONLINUX"] = env["XL_WINEONMAC"] = "true";
        info.Arguments = $"\"{executable}\"";
        return info;
    }
}
