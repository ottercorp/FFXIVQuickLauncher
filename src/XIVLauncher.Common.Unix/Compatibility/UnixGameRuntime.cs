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

public abstract partial class UnixGameRuntime : IGameRuntime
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

    public virtual void ConfigureMacDxmt(MacDxmtOptions options) { }

    private Dictionary<string, string> launchEnvironment = new();

    public void ConfigureEnvironment(string? debug, string? variables)
    {
        if (!UnixLaunchEnvironment.TryParse(debug, variables, out var parsed, out var line))
            throw new FormatException($"Wine 环境变量配置无效（第 {line} 行）");
        launchEnvironment = parsed;
    }

    protected abstract ProcessStartInfo CreateBaseStartInfo();

    protected abstract IReadOnlyList<string> CreateExecutableArguments(string executable);

    protected abstract string FormatExecutableArguments(string executable);

    protected internal abstract ProcessStartInfo CreateRegExeStartInfo(IReadOnlyList<string> arguments);

    protected ProcessStartInfo CreateToolStartInfo(IReadOnlyList<string> arguments)
    {
        var info = CreateBaseStartInfo();
        info.UseShellExecute = false;
        foreach (var key in HostDotnetEnvironmentVariables)
            info.Environment.Remove(key);
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        return info;
    }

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
        foreach (var pair in launchEnvironment)
            info.Environment[pair.Key] = pair.Value;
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
        try
        {
            previous.Add(launcher.Id);
        }
        catch (InvalidOperationException)
        {
            // Launcher may have exited or have no associated PID.
        }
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
    {
        var seenPids = new HashSet<int> { Environment.ProcessId };
        var matches = new List<Process>();

        foreach (var candidate in Process.GetProcessesByName(gameExe.Name)
                     .Concat(Process.GetProcessesByName(Path.GetFileNameWithoutExtension(gameExe.Name))))
        {
            if (seenPids.Add(candidate.Id))
                matches.Add(candidate);
            else
                candidate.Dispose();
        }

        if (OperatingSystem.IsMacOS())
        {
            foreach (var candidate in FindMacOsGameProcesses(gameExe, seenPids))
                matches.Add(candidate);
        }

        return matches;
    }

    public bool IsGameRunningByCommandLine(DirectoryInfo gameDirectory)
    {
        if (!OperatingSystem.IsMacOS())
            return false;

        var gameExe = new FileInfo(Path.Combine(gameDirectory.FullName, "game", "ffxiv_dx11.exe"));
        return FindMacOsGamePids(gameExe).Count != 0;
    }

    private static IReadOnlyList<int> FindMacOsGamePids(FileInfo gameExe)
    {
        string output;
        try
        {
            var info = new ProcessStartInfo("/bin/ps")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            };
            info.ArgumentList.Add("-axww");
            info.ArgumentList.Add("-o");
            info.ArgumentList.Add("pid=,args=");

            using var ps = Process.Start(info);
            if (ps == null)
                return Array.Empty<int>();

            output = ps.StandardOutput.ReadToEnd();
            if (!ps.WaitForExit(5000))
            {
                try { ps.Kill(); } catch { /* ignored */ }
            }
        }
        catch
        {
            return Array.Empty<int>();
        }

        return ParseMatchingGamePids(output, gameExe);
    }

    private static IEnumerable<Process> FindMacOsGameProcesses(FileInfo gameExe, HashSet<int> seenPids)
    {
        var processes = new List<Process>();
        foreach (var pid in FindMacOsGamePids(gameExe))
        {
            if (!seenPids.Add(pid))
                continue;

            try
            {
                processes.Add(Process.GetProcessById(pid));
            }
            catch (ArgumentException)
            {
                // Process exited between ps and GetProcessById.
            }
            catch (InvalidOperationException)
            {
                // Process exited between ps and GetProcessById.
            }
        }

        return processes;
    }

    internal static IReadOnlyList<int> ParseMatchingGamePids(string psOutput, FileInfo gameExe)
    {
        var pids = new List<int>();
        if (string.IsNullOrWhiteSpace(psOutput))
            return pids;

        using var reader = new StringReader(psOutput);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var trimmed = line.TrimStart();
            if (trimmed.Length == 0)
                continue;

            var splitIndex = 0;
            while (splitIndex < trimmed.Length && !char.IsWhiteSpace(trimmed[splitIndex]))
                splitIndex++;

            if (splitIndex == 0 || !int.TryParse(trimmed.AsSpan(0, splitIndex), out var pid) || pid <= 0)
                continue;

            var commandLine = trimmed[splitIndex..].TrimStart();
            if (IsMatchingGameCommandLine(commandLine, gameExe))
                pids.Add(pid);
        }

        return pids;
    }

    internal static bool IsMatchingGameCommandLine(string commandLine, FileInfo gameExe)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
            return false;

        var trimmed = commandLine.TrimStart();
        var unquoted = trimmed.StartsWith('"') ? trimmed[1..] : trimmed;

        if (StartsWithExecutableToken(unquoted, WindowsPath(gameExe.FullName)) ||
            StartsWithExecutableToken(unquoted, Path.GetFullPath(gameExe.FullName)))
        {
            return true;
        }

        var exeName = gameExe.Name;
        var searchStart = 0;
        while (searchStart <= unquoted.Length - exeName.Length)
        {
            var index = unquoted.IndexOf(exeName, searchStart, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
                break;

            searchStart = index + 1;

            var leftOk = index == 0 || unquoted[index - 1] is '\\' or '/' or '"' || char.IsWhiteSpace(unquoted[index - 1]);
            var rightIndex = index + exeName.Length;
            var rightOk = rightIndex == unquoted.Length || char.IsWhiteSpace(unquoted[rightIndex]) || unquoted[rightIndex] == '"';
            if (!leftOk || !rightOk)
                continue;

            var prefix = unquoted[..index];
            if (prefix.Length == 0)
                return true;

            if (ContainsEarlierExecutable(prefix) ||
                prefix.Contains("--", StringComparison.Ordinal) ||
                prefix.Contains('='))
            {
                continue;
            }

            if (prefix[^1] is '\\' or '/')
            {
                if (IsDirectExecutablePathPrefix(prefix) || IsWineLauncherPrefix(prefix))
                    return true;
            }
            else if (char.IsWhiteSpace(prefix[^1]) || prefix[^1] == '"')
            {
                if (IsWineLauncherPrefix(prefix))
                    return true;
            }
        }

        return false;
    }

    private static bool StartsWithExecutableToken(string text, string target)
        => text.StartsWith(target, StringComparison.OrdinalIgnoreCase) &&
           (text.Length == target.Length || char.IsWhiteSpace(text[target.Length]) || text[target.Length] == '"');

    private static bool ContainsEarlierExecutable(string prefix)
    {
        var searchStart = 0;
        while (searchStart <= prefix.Length - 4)
        {
            var index = prefix.IndexOf(".exe", searchStart, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
                break;

            var endIndex = index + 4;
            if (endIndex == prefix.Length || char.IsWhiteSpace(prefix[endIndex]) || prefix[endIndex] == '"')
                return true;

            searchStart = index + 1;
        }

        return false;
    }

    private static bool IsDirectExecutablePathPrefix(string prefix)
    {
        var hasRootedStart =
            (prefix.Length >= 3 && char.IsLetter(prefix[0]) && prefix[1] == ':' && (prefix[2] == '\\' || prefix[2] == '/')) ||
            prefix.StartsWith('/') ||
            prefix.StartsWith(".\\", StringComparison.Ordinal) ||
            prefix.StartsWith("./", StringComparison.Ordinal);
        if (!hasRootedStart)
            return false;

        for (var i = 1; i < prefix.Length; i++)
        {
            if (!char.IsWhiteSpace(prefix[i - 1]))
                continue;

            if (prefix[i] == '/')
                return false;

            if (i + 2 < prefix.Length && char.IsLetter(prefix[i]) && prefix[i + 1] == ':' && (prefix[i + 2] == '\\' || prefix[i + 2] == '/'))
                return false;
        }

        return true;
    }

    private static bool IsWineLauncherPrefix(string prefix)
    {
        string launcherPart;
        if (prefix[^1] is '\\' or '/')
        {
            var boundary = -1;
            for (var i = prefix.Length - 2; i >= 0; i--)
            {
                if (!char.IsWhiteSpace(prefix[i]))
                    continue;

                var next = i + 1;
                if (next < prefix.Length &&
                    (prefix[next] == '/' ||
                     prefix[next] == '"' ||
                     (next + 2 < prefix.Length && char.IsLetter(prefix[next]) && prefix[next + 1] == ':' && (prefix[next + 2] == '\\' || prefix[next + 2] == '/'))))
                {
                    boundary = i;
                    break;
                }
            }

            if (boundary < 0)
                return false;

            launcherPart = prefix[..boundary];
        }
        else
        {
            launcherPart = prefix;
        }

        var trimmedLauncher = launcherPart.Trim().TrimEnd('"');
        if (trimmedLauncher.Length == 0)
            return false;

        var lastSep = trimmedLauncher.LastIndexOfAny(new[] { '/', '\\' });
        var binaryName = lastSep >= 0 ? trimmedLauncher[(lastSep + 1)..] : trimmedLauncher;
        return binaryName.Equals("wine", StringComparison.OrdinalIgnoreCase) ||
               binaryName.Equals("wine64", StringComparison.OrdinalIgnoreCase) ||
               binaryName.Equals("wine-preloader", StringComparison.OrdinalIgnoreCase) ||
               binaryName.Equals("wine64-preloader", StringComparison.OrdinalIgnoreCase);
    }
}
