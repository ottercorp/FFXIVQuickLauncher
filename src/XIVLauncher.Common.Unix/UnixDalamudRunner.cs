#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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

    internal static string ResolveRuntimeWindowsPath(string? overrideRuntime, DirectoryInfo defaultRuntime)
    {
        if (string.IsNullOrWhiteSpace(overrideRuntime))
            return UnixGameRuntime.WindowsPath(defaultRuntime.FullName);

        var trimmed = overrideRuntime.Trim();
        if (trimmed.Length >= 3 && char.IsLetter(trimmed[0]) && trimmed[1] == ':' && (trimmed[2] == '\\' || trimmed[2] == '/'))
            return trimmed.Replace('/', '\\');

        return UnixGameRuntime.WindowsPath(trimmed);
    }

    internal static void ApplyRuntimeEnvironment(IDictionary<string, string> environment, DirectoryInfo defaultRuntime, string? overrideRuntime = null)
    {
        var runtimeWindowsPath = ResolveRuntimeWindowsPath(overrideRuntime, defaultRuntime);
        environment["DALAMUD_RUNTIME"] = runtimeWindowsPath;
        environment["DOTNET_ROOT"] = runtimeWindowsPath;
        environment["DOTNET_ROOT_X64"] = runtimeWindowsPath;
        environment["DOTNET_MULTILEVEL_LOOKUP"] = "0";
    }

    public Process? Run(FileInfo runner, bool fakeLogin, bool noPlugins, bool noThirdPlugins, FileInfo gameExe, string gameArgs, IDictionary<string, string> environment, DalamudLoadMethod loadMethod, DalamudStartInfo startInfo)
    {
        var gameExePath = UnixGameRuntime.WindowsPath(gameExe.FullName);
        startInfo.LoggingPath = UnixGameRuntime.WindowsPath(startInfo.LoggingPath);
        startInfo.WorkingDirectory = UnixGameRuntime.WindowsPath(startInfo.WorkingDirectory);
        startInfo.ConfigurationPath = UnixGameRuntime.WindowsPath(startInfo.ConfigurationPath);
        startInfo.PluginDirectory = UnixGameRuntime.WindowsPath(startInfo.PluginDirectory);
        startInfo.AssetDirectory = UnixGameRuntime.WindowsPath(startInfo.AssetDirectory);
        // Finder can start us in /. Its Wine path (Z:\) escapes the closing quote.
        var launcherDirectory = UnixGameRuntime.WindowsPath(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));

        ApplyRuntimeEnvironment(environment, dotnetRuntime, Environment.GetEnvironmentVariable("DALAMUD_RUNTIME"));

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
            DalamudInjectorArgs.LauncherDirectory(launcherDirectory)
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
        return compatibility.StartAndWaitForGame(
            gameExe,
            () => compatibility.Start(runner.FullName, gameExe.DirectoryName!,
                string.Join(" ", launchArguments), environment),
            message => new DalamudRunnerException(message));
    }
}
