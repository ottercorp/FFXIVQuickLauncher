#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using XIVLauncher.Common.PlatformAbstractions;

namespace XIVLauncher.Common.Unix.Compatibility;

public abstract class UnixGameRuntime : IGameRuntime
{
    public abstract string PathHint { get; }

    public abstract Task PrepareAsync(string? customPath, DirectoryInfo gameDirectory,
        Action<string> progress, CancellationToken cancellationToken);

    protected abstract ProcessStartInfo CreateStartInfo(string executable);

    protected static string RequireExecutable(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path))
            throw new FileNotFoundException($"找不到运行程序，请在游戏设置中检查路径：{path}");

        const UnixFileMode execute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        if ((File.GetUnixFileMode(path) & execute) == 0)
            throw new UnauthorizedAccessException($"运行程序没有执行权限：{path}");
        return path;
    }

    // Proton and the XIV on Mac Wine runtime both map the host filesystem to Z:.
    public static string WindowsPath(string path) => @"Z:" + Path.GetFullPath(path).Replace('/', '\\');

    public Process Start(string executable, string workingDirectory, string arguments,
        IDictionary<string, string> environment)
    {
        var info = CreateStartInfo(executable);
        info.UseShellExecute = false;
        info.WorkingDirectory = workingDirectory;
        foreach (var pair in environment)
            info.Environment[pair.Key] = pair.Value;

        // The launcher supplies an already formatted Windows argument string. No shell involved.
        if (!string.IsNullOrEmpty(arguments))
            info.Arguments += " " + arguments;

        return Process.Start(info) ?? throw new IOException($"无法启动 {info.FileName}");
    }
}
