#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using XIVLauncher.Common.Dalamud;
using XIVLauncher.Common.PlatformAbstractions;
using XIVLauncher.Common.Unix.Compatibility;

namespace XIVLauncher.Common.Unix;

public class UnixGameRunner : IGameRunner
{
    private readonly UnixGameRuntime compatibility;
    private readonly DalamudLauncher dalamudLauncher;
    private readonly bool dalamudOk;
    private readonly string? argLauncherPath;

    public UnixGameRunner(UnixGameRuntime compatibility, DalamudLauncher dalamudLauncher, bool dalamudOk, string? argLauncherPath = null)
    {
        this.compatibility = compatibility;
        this.dalamudLauncher = dalamudLauncher;
        this.dalamudOk = dalamudOk;
        this.argLauncherPath = argLauncherPath;
    }

    public Process? Start(string path, string workingDirectory, string arguments, IDictionary<string, string> environment, DpiAwareness dpiAwareness)
    {
        if (dalamudOk)
        {
            return this.dalamudLauncher.Run(new FileInfo(path), arguments, environment);
        }
        else
        {
            var launcherPath = ResolveArgLauncherPath(this.argLauncherPath);
            var launcherArgs = BuildArgLauncherArguments(path, arguments);
            return compatibility.StartAndWaitForGame(
                new FileInfo(path),
                () => compatibility.Start(launcherPath, workingDirectory, launcherArgs, environment),
                message => new InvalidOperationException($"FfxivArgLauncher 启动游戏失败：{message}"));
        }
    }

    internal static IReadOnlyList<string> BuildArgLauncherArguments(string gameExePath, string gameArguments)
        => new[] { UnixGameRuntime.WindowsPath(gameExePath), gameArguments ?? string.Empty };

    internal static string ResolveArgLauncherPath(string? overridePath = null, string? baseDirectory = null, string? resourcesPath = null)
    {
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            if (File.Exists(overridePath))
                return overridePath;

            throw new FileNotFoundException($"找不到 FfxivArgLauncher.exe：{overridePath}", overridePath);
        }

        var baseDir = baseDirectory ?? AppContext.BaseDirectory;
        var resDir = resourcesPath ?? Paths.ResourcesPath;
        var candidates = new[]
        {
            Path.Combine(baseDir, "FfxivArgLauncher", "FfxivArgLauncher.exe"),
            Path.Combine(baseDir, "FfxivArgLauncher.exe"),
            Path.Combine(resDir, "FfxivArgLauncher", "FfxivArgLauncher.exe"),
            Path.Combine(resDir, "FfxivArgLauncher.exe")
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
                return candidate;
        }

        throw new FileNotFoundException($"找不到 FfxivArgLauncher.exe（已检查 {baseDir} 及 Resources 目录），无法在未启用 Dalamud 时启动游戏。");
    }
}