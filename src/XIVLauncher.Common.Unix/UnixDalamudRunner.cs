#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using XIVLauncher.Common.Dalamud;
using XIVLauncher.Common.PlatformAbstractions;
using XIVLauncher.Common.Unix.Compatibility;

namespace XIVLauncher.Common.Unix;

public class UnixDalamudRunner : IDalamudRunner
{
    private readonly UnixGameRuntime compatibility;
    private readonly DirectoryInfo dotnetRuntime;

    public UnixDalamudRunner(UnixGameRuntime compatibility, DirectoryInfo dotnetRuntime)
    {
        this.compatibility = compatibility;
        this.dotnetRuntime = dotnetRuntime;
    }

    public Process? Run(FileInfo runner, bool fakeLogin, bool noPlugins, bool noThirdPlugins, FileInfo gameExe, string gameArgs, IDictionary<string, string> environment, DalamudLoadMethod loadMethod, DalamudStartInfo startInfo)
    {
        var gameExePath = UnixGameRuntime.WindowsPath(gameExe.FullName);
        var dotnetRuntimePath = UnixGameRuntime.WindowsPath(dotnetRuntime.FullName);
        startInfo.LoggingPath = UnixGameRuntime.WindowsPath(startInfo.LoggingPath);
        startInfo.WorkingDirectory = UnixGameRuntime.WindowsPath(startInfo.WorkingDirectory);
        startInfo.ConfigurationPath = UnixGameRuntime.WindowsPath(startInfo.ConfigurationPath);
        startInfo.PluginDirectory = UnixGameRuntime.WindowsPath(startInfo.PluginDirectory);
        startInfo.AssetDirectory = UnixGameRuntime.WindowsPath(startInfo.AssetDirectory);
        startInfo.LauncherDirectory = UnixGameRuntime.WindowsPath(startInfo.LauncherDirectory);

        var prevDalamudRuntime = Environment.GetEnvironmentVariable("DALAMUD_RUNTIME");
        if (string.IsNullOrWhiteSpace(prevDalamudRuntime))
            environment.Add("DALAMUD_RUNTIME", dotnetRuntimePath);

        var launchArguments = new List<string>
        {
            DalamudInjectorArgs.LAUNCH,
            DalamudInjectorArgs.Mode(loadMethod == DalamudLoadMethod.EntryPoint ? "entrypoint" : "inject"),
            DalamudInjectorArgs.Game(gameExePath),
            DalamudInjectorArgs.WorkingDirectory(startInfo.WorkingDirectory),
            DalamudInjectorArgs.ConfigurationPath(startInfo.ConfigurationPath),
            DalamudInjectorArgs.LoggingPath(startInfo.LoggingPath),
            DalamudInjectorArgs.PluginDirectory(startInfo.PluginDirectory),
            DalamudInjectorArgs.AssetDirectory(startInfo.AssetDirectory),
            DalamudInjectorArgs.ClientLanguage((int)startInfo.Language),
            DalamudInjectorArgs.DelayInitialize(startInfo.DelayInitializeMs),
            DalamudInjectorArgs.TsPackB64(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(startInfo.TroubleshootingPackData))),
            DalamudInjectorArgs.LauncherDirectory(startInfo.LauncherDirectory)
        };

        if (loadMethod == DalamudLoadMethod.ACLonly)
            launchArguments.Add(DalamudInjectorArgs.WITHOUT_DALAMUD);

        if (fakeLogin)
            launchArguments.Add(DalamudInjectorArgs.FAKE_ARGUMENTS);

        if (noPlugins)
            launchArguments.Add(DalamudInjectorArgs.NO_PLUGIN);

        if (noThirdPlugins)
            launchArguments.Add(DalamudInjectorArgs.NO_THIRD_PARTY);

        launchArguments.Add("--");
        launchArguments.Add(gameArgs);

        // Stock Proton does not provide the patched Wine debugger's "info procmap".
        // Track the newly launched client, not the short-lived launcher or an existing client.
        var previous = GameProcesses(gameExe).Select(p =>
        {
            using (p) return p.Id;
        }).ToHashSet();
        using var launcher = compatibility.Start(runner.FullName, gameExe.DirectoryName!,
            string.Join(" ", launchArguments), environment);
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromMinutes(2))
        {
            foreach (var process in GameProcesses(gameExe))
            {
                if (!previous.Contains(process.Id))
                    return process;
                process.Dispose();
            }
            if (launcher.HasExited && launcher.ExitCode != 0)
                throw new DalamudRunnerException($"Game launcher exited with code {launcher.ExitCode}.");
            Thread.Sleep(250);
        }
        throw new DalamudRunnerException("Timed out waiting for the Wine game client.");
    }

    private static IEnumerable<Process> GameProcesses(FileInfo gameExe)
        => Process.GetProcessesByName(gameExe.Name)
            .Concat(Process.GetProcessesByName(Path.GetFileNameWithoutExtension(gameExe.Name)));
}
