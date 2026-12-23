using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CheapLoc;
using Serilog;
using XIVLauncher.Common;
using XIVLauncher.Common.Game.Patch;
using XIVLauncher.Common.Util;
using XIVLauncher.PlatformAbstractions;
using XIVLauncher.Services;

namespace XIVLauncher
{
    public static class AppUtil
    {
        /// <summary>
        ///     Gets the git hash value from the assembly
        ///     or null if it cannot be found.
        /// </summary>
        public static string GetGitHash()
        {
            var entryAsm = Assembly.GetEntryAssembly();
            var entryHash = entryAsm?.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "GitHash")?.Value;
            if (!string.IsNullOrEmpty(entryHash))
                return entryHash;

            var asm = Assembly.GetExecutingAssembly();
            var attrs = asm.GetCustomAttributes<AssemblyMetadataAttribute>();
            return attrs.FirstOrDefault(a => a.Key == "GitHash")?.Value;
        }

        /// <summary>
        ///     Gets the build origin from the assembly
        ///     or null if it cannot be found.
        /// </summary>
        public static string GetBuildOrigin()
        {
            var entryAsm = Assembly.GetEntryAssembly();
            var entryOrigin = entryAsm?.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "BuildOrigin")?.Value;
            if (!string.IsNullOrEmpty(entryOrigin))
                return entryOrigin;

            var asm = Assembly.GetExecutingAssembly();
            var attrs = asm.GetCustomAttributes<AssemblyMetadataAttribute>();
            return attrs.FirstOrDefault(a => a.Key == "BuildOrigin")?.Value;
        }

        // Native AOT file versions omit the release revision and preview number.
        public static string UnixReleaseTag { get; } = ReadUnixReleaseTag();

        private static string ReadUnixReleaseTag()
        {
            if (OperatingSystem.IsWindows())
                return null;
            try
            {
                var marker = Path.Combine(Paths.ResourcesPath, "launcher-release");
                return File.Exists(marker) ? File.ReadAllText(marker).Trim() : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warning(ex, "Could not read launcher release tag");
                return null;
            }
        }

        public static string GetAssemblyVersion()
        {
            if (!string.IsNullOrEmpty(UnixReleaseTag))
                return UnixReleaseTag;

            var processPath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(processPath))
            {
                var fvi = FileVersionInfo.GetVersionInfo(processPath);
                if (!string.IsNullOrEmpty(fvi.FileVersion))
                    return fvi.FileVersion;
            }

            var assembly = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
            return assembly.GetName().Version?.ToString() ?? string.Empty;
        }

        public static string GetFromResources(string resourceName)
        {
            var asm = typeof(LauncherAppState).Assembly;
            using var stream = asm.GetManifestResourceStream(resourceName);
            using var reader = new StreamReader(stream);

            return reader.ReadToEnd();
        }

        private static string GetDefaultPath(string companyName, string gameName) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), $"{companyName}\\{gameName}");

        private static string[] GetCommonPaths(string companyName1, string companyName2, string gameName, string rebootName)
        {
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var paths = new List<string>();
            var drives = DriveInfo.GetDrives().Select(info => info.Name);

            var commonPaths = new string[]
            {
                $"Steam\\steamapps\\common\\{gameName} Online",
                $"Steam\\steamapps\\common\\{gameName} - {rebootName}",
                $"{companyName1}{companyName2}\\{gameName} - {rebootName}",
                $"\\{gameName} - {rebootName}",
                $"Games\\{companyName1}{companyName2}\\{gameName} - {rebootName}",
                $"Games\\{companyName1} {companyName2}\\{gameName} - {rebootName}",
            };

            foreach (var commonPath in commonPaths)
            {
                paths.Add(Path.Combine(programFiles, commonPath));

                foreach (var drive in drives)
                {
                    paths.Add(Path.Combine(drive, commonPath));
                    paths.Add(Path.Combine(drive, "Program Files (x86)", commonPath));
                }
            }

            paths.Add(Path.Combine(programFiles, $"{gameName} - {rebootName}"));

            return paths.ToArray();
        }

        private static readonly int[] ValidSteamAppIds = new int[] {
            39210, // Paid version
            312060, // Free trial version
        };

        public static string TryGamePaths()
        {
            const string CN_1 = "Square";
            const string CN_2 = "Enix";
            const string GN = "FINAL FANTASY XIV";
            const string RN = "A Realm Reborn";

            var defaultPath = GetDefaultPath($"{CN_1}{CN_2}", $"{GN} - {RN}");

            try
            {
                return AppServices.Platform.TryDetectGamePath() ?? defaultPath;
            }
            catch (Exception)
            {
                return defaultPath;
            }
        }

        /// <summary>
        /// Check if any file in the game directory is currently being used, and yell at the user if any.
        /// 
        /// This function works on best effort basis, and is slow.
        /// </summary>
        /// <param name="messageGenerator">Function that returns the relevant message.</param>
        /// <param name="dialogService">Optional dialog service override.</param>
        /// <returns>False if cancelled.</returns>
        public static bool TryYellOnGameFilesBeingOpen(Func<int, string> messageGenerator, IDialogService dialogService = null)
        {
            try
            {
                while (true)
                {
                    var programs = AppServices.Platform.GetInterferingProcesses(
                        PatchVerifier.GetRelevantFiles(Path.Combine(CommonSettings.Instance.GamePath.FullName, "game")));

                    if (programs.Count == 0)
                        break;

                    switch (DialogBuilder
                            .NewFrom(messageGenerator(programs.Count))
                            .WithDescription(string.Join("\n",
                                programs
                                    .Select(x =>
                                    {
                                        if (x.ModuleName == null && x.WindowTitle == null)
                                            return $"{x.AppName} ({x.ProcessId})";

                                        string exeName = x.ModuleName ?? "??";
                                        string title = x.WindowTitle ?? string.Empty;
                                        if (string.IsNullOrEmpty(title) || title == x.AppName)
                                            return $"{x.AppName} ({x.ProcessId}: {exeName})";

                                        return $"{x.AppName} ({x.ProcessId}: {exeName}, \"{title}\")";
                                    })))
                            .WithIcon(DialogIcon.Information)
                            .WithButtons(DialogButtons.YesNoCancel)
                            .WithYesButtonText(Loc.Localize("Refresh", "_Refresh"))
                            .WithNoButtonText(Loc.Localize("Ignore", "_Ignore"))
                            .WithDefaultResult(DialogResult.Yes)
                            .Show(dialogService))
                    {
                        case DialogResult.Yes:
                            break;

                        case DialogResult.No:
                            return true;

                        case DialogResult.Cancel:
                            return false;
                    }
                }
            }
            catch (Exception)
            {
                // ignore, as this is on a best-effort basis anyway.
            }

            return true;
        }

        public static IEnumerable<int> GetGameProcessIds()
        {
            var prcesses = Process.GetProcesses()
            .Where(p => p.ProcessName == "ffxiv_dx11")
            .Where(p => !p.MainWindowTitle.Contains("FINAL FANTASY XIV"));
            if (PlatformHelpers.IsElevated())
            {
                prcesses = prcesses.Where(p => !p.HasExited);
            }

            return prcesses.Select(p => p.Id);
        }

        public static IEnumerable<Process> GetGameProcess()
        {
            var prcesses = Process.GetProcesses()
            .Where(p => p.ProcessName == "ffxiv_dx11")
            //.Where(p => p.ProcessName == "Notepad")
            .Where(p => !p.MainWindowTitle.Contains("FINAL FANTASY XIV"));
            if (PlatformHelpers.IsElevated())
            {
                prcesses = prcesses.Where(p => !p.HasExited);
            }

            return prcesses;
        }

        public static void BringProcessMainWindowToFront(int pid)
        {
            AppServices.Platform.BringProcessMainWindowToFront(pid);
        }
    }
}
