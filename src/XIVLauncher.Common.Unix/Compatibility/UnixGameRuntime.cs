#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using XIVLauncher.Common.PlatformAbstractions;

namespace XIVLauncher.Common.Unix.Compatibility;

public abstract class UnixGameRuntime : IGameRuntime
{
    private static readonly string[] HostDotnetEnvironmentVariables =
    {
        "DOTNET_ROOT",
        "DOTNET_ROOT_X64",
        "DOTNET_ROOT_ARM64",
        "DOTNET_ROOT(x86)",
        "DOTNET_HOST_PATH",
    };

    public abstract string PathHint { get; }

    public abstract Task PrepareAsync(string? customPath, DirectoryInfo gameDirectory,
        Action<string> progress, CancellationToken cancellationToken);

    protected abstract ProcessStartInfo CreateBaseStartInfo();

    protected abstract IReadOnlyList<string> CreateExecutableArguments(string executable);

    protected abstract string FormatExecutableArguments(string executable);

    protected static string RequireExecutable(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path))
            throw new FileNotFoundException($"找不到运行程序，请在游戏设置中检查路径：{path}");

        const UnixFileMode execute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        if ((File.GetUnixFileMode(path) & execute) == 0)
            throw new UnauthorizedAccessException($"运行程序没有执行权限：{path}");
        return path;
    }

    // Proton and Wine both map the host filesystem to Z:.
    public static string WindowsPath(string path) => @"Z:" + Path.GetFullPath(path).Replace('/', '\\');

    private ProcessStartInfo CreateConfiguredStartInfo(string workingDirectory, IDictionary<string, string> environment)
    {
        var info = CreateBaseStartInfo();
        info.UseShellExecute = false;
        info.WorkingDirectory = workingDirectory;
        foreach (var key in HostDotnetEnvironmentVariables)
            info.Environment.Remove(key);
        foreach (var pair in environment)
            info.Environment[pair.Key] = pair.Value;
        return info;
    }

    internal ProcessStartInfo BuildStartInfo(string executable, string workingDirectory, string arguments,
        IDictionary<string, string> environment)
    {
        var info = CreateConfiguredStartInfo(workingDirectory, environment);

        // The launcher supplies an already formatted Windows argument string. No shell involved.
        info.Arguments = FormatExecutableArguments(executable);
        if (!string.IsNullOrEmpty(arguments))
            info.Arguments += " " + arguments;

        return info;
    }

    internal ProcessStartInfo BuildStartInfo(string executable, string workingDirectory, IReadOnlyList<string> arguments,
        IDictionary<string, string> environment)
    {
        var info = CreateConfiguredStartInfo(workingDirectory, environment);

        foreach (var arg in CreateExecutableArguments(executable))
            info.ArgumentList.Add(arg);

        foreach (var arg in arguments)
            info.ArgumentList.Add(arg);

        return info;
    }

    public Process Start(string executable, string workingDirectory, string arguments,
        IDictionary<string, string> environment)
        => StartProcess(BuildStartInfo(executable, workingDirectory, arguments, environment), executable, workingDirectory);

    public Process Start(string executable, string workingDirectory, IReadOnlyList<string> arguments,
        IDictionary<string, string> environment)
        => StartProcess(BuildStartInfo(executable, workingDirectory, arguments, environment), executable, workingDirectory);

    private static Process StartProcess(ProcessStartInfo info, string executable, string workingDirectory)
    {
        Log.Information("Starting Unix runtime {Runtime} for {Executable} (cwd: {WorkingDirectory})",
            info.FileName, executable, workingDirectory);

        return Process.Start(info) ?? throw new IOException($"无法启动 {info.FileName}");
    }

    public Process StartAndWaitForGame(
        FileInfo gameExe,
        Func<Process> startLauncher,
        Func<string, Exception> createError,
        TimeSpan? timeout = null)
    {
        var effectiveTimeout = timeout ?? TimeSpan.FromMinutes(2);
        var previous = GameProcesses(gameExe).Select(p =>
        {
            using (p) return p.Id;
        }).ToHashSet();

        using var launcher = startLauncher();
        var timer = Stopwatch.StartNew();
        DateTime? launcherExitedAt = null;
        var exitGraceWindow = TimeSpan.FromSeconds(5);

        while (timer.Elapsed < effectiveTimeout)
        {
            var matched = FindNewGameProcess(gameExe, previous);
            if (matched != null)
                return matched;

            if (launcher.HasExited)
            {
                matched = FindNewGameProcess(gameExe, previous);
                if (matched != null)
                    return matched;

                if (launcher.ExitCode != 0)
                    throw createError($"Game launcher exited with code {launcher.ExitCode}.");

                launcherExitedAt ??= DateTime.UtcNow;
                if (DateTime.UtcNow - launcherExitedAt.Value >= exitGraceWindow)
                    throw createError("Game launcher exited without starting the game client.");
            }

            Thread.Sleep(250);
        }

        throw createError("Timed out waiting for the Wine game client.");
    }

    private static Process? FindNewGameProcess(FileInfo gameExe, HashSet<int> previous)
    {
        Process? matched = null;
        foreach (var process in GameProcesses(gameExe))
        {
            if (matched == null && !previous.Contains(process.Id))
            {
                matched = process;
                continue;
            }

            process.Dispose();
        }

        return matched;
    }

    private static IEnumerable<Process> GameProcesses(FileInfo gameExe)
        => Process.GetProcessesByName(gameExe.Name)
            .Concat(Process.GetProcessesByName(Path.GetFileNameWithoutExtension(gameExe.Name)));
}
