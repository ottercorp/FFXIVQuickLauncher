using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using XIVLauncher.Common.PlatformAbstractions;
using XIVLauncher.Common.Unix;
using XIVLauncher.Common.Unix.Compatibility;

namespace XIVLauncher.Common.Tests
{
    [TestClass]
    public class UnixGameLaunchTests
    {
        [TestMethod]
        public void BuildArgLauncherArguments_PreservesEncryptedArgsAsSecondArgument()
        {
            var gamePath = Path.Combine(Path.GetTempPath(), "FFXIVCN", "game", "ffxiv_dx11.exe");
            const string encryptedArgs = "//**sqex0003abcd1234f**//";

            var args = UnixGameRunner.BuildArgLauncherArguments(gamePath, encryptedArgs);

            Assert.AreEqual(2, args.Count);
            Assert.AreEqual(UnixGameRuntime.WindowsPath(gamePath), args[0]);
            Assert.AreEqual(encryptedArgs, args[1]);
        }

        [TestMethod]
        public void BuildArgLauncherArguments_PreservesSpaceSeparatedArgsAsSingleSecondArgument()
        {
            var gamePath = Path.Combine(Path.GetTempPath(), "FFXIVCN", "game", "ffxiv_dx11.exe");
            const string plainArgs = "-AppID=100001900 -AreaID=1 DEV.TestSID=abc XL.SndaId=123";

            var args = UnixGameRunner.BuildArgLauncherArguments(gamePath, plainArgs);

            Assert.AreEqual(2, args.Count);
            Assert.AreEqual(UnixGameRuntime.WindowsPath(gamePath), args[0]);
            Assert.AreEqual(plainArgs, args[1]);
        }

        [TestMethod]
        public void LinuxProton_BuildStartInfo_WithArgumentList_UsesProtonRunAndPreservesArgv()
        {
            var proton = new LinuxProton();
            proton.ConfigureForTest("/opt/proton/proton", "/games/ffxiv", "/home/user/.config/XIVLauncherCN/proton/compatdata");

            var argLauncherPath = Path.Combine(Path.GetTempPath(), "xl", "FfxivArgLauncher", "FfxivArgLauncher.exe");
            var gameExePath = Path.Combine(Path.GetTempPath(), "FFXIVCN", "game", "ffxiv_dx11.exe");
            var workingDir = Path.GetDirectoryName(gameExePath)!;
            var launcherArgs = UnixGameRunner.BuildArgLauncherArguments(gameExePath, "DEV.TestSID=abc XL.SndaId=123");

            var startInfo = proton.BuildStartInfo(
                argLauncherPath,
                workingDir,
                launcherArgs,
                new Dictionary<string, string> { ["CUSTOM_ENV"] = "1" });

            Assert.AreEqual("/opt/proton/proton", startInfo.FileName);
            Assert.AreEqual(string.Empty, startInfo.Arguments);
            Assert.IsFalse(startInfo.UseShellExecute);
            Assert.AreEqual(workingDir, startInfo.WorkingDirectory);
            CollectionAssert.AreEqual(
                new[]
                {
                    "run",
                    UnixGameRuntime.WindowsPath(argLauncherPath),
                    UnixGameRuntime.WindowsPath(gameExePath),
                    "DEV.TestSID=abc XL.SndaId=123"
                },
                startInfo.ArgumentList.ToArray());
            Assert.AreEqual("true", startInfo.Environment["XL_WINEONLINUX"]);
            Assert.AreEqual("umu-0", startInfo.Environment["UMU_ID"]);
            Assert.AreEqual("0", startInfo.Environment["DOTNET_EnableWriteXorExecute"]);
            Assert.AreEqual("1", startInfo.Environment["CUSTOM_ENV"]);
        }

        [TestMethod]
        public void MacWine_ModifierKeysToEnable_NewPrefixEnablesBothSides()
        {
            CollectionAssert.AreEquivalent(
                new[] { "LeftOptionIsAlt", "RightOptionIsAlt", "LeftCommandIsCtrl", "RightCommandIsCtrl" },
                MacWine.ModifierKeysToEnable(Array.Empty<string>()));
        }

        [TestMethod]
        public void MacWine_ModifierKeysToEnable_RepairsDisabledAndMissingGlobalValues()
        {
            var lines = new[]
            {
                @"[Software\\Wine\\Mac Driver] 1700000000",
                "\"leftoptionisalt\"=\"Y\"",
                "\"RightOptionIsAlt\"=\"n\"",
                @"[Software\\Wine\\AppDefaults\\FFXIV_DX11.EXE\\Mac Driver] 1700000001",
                "\"RightCommandIsCtrl\"=\"y\"",
                @"[Software\\Wine\\AppDefaults\\other.exe\\Mac Driver]",
                "\"LeftCommandIsCtrl\"=\"n\"",
                @"[Control Panel\\Desktop]",
                "\"RightOptionIsAlt\"=\"y\"",
            };

            CollectionAssert.AreEquivalent(new[] { "RightOptionIsAlt", "LeftCommandIsCtrl", "RightCommandIsCtrl" },
                MacWine.ModifierKeysToEnable(lines));
        }

        [TestMethod]
        public void MacWine_ModifierKeysToEnable_AlreadyConfiguredSkipsAllWrites()
        {
            var lines = new[]
            {
                @"[Software\\Wine\\Mac Driver] 1700000000",
                "#time=1dac00000000000",
                "\"LeftOptionIsAlt\"=\"y\"",
                "\"RightOptionIsAlt\"=\"y\"",
                "\"LeftCommandIsCtrl\"=\"y\"",
                "\"RightCommandIsCtrl\"=\"y\"",
            };

            Assert.AreEqual(0, MacWine.ModifierKeysToEnable(lines).Count);
        }

        [TestMethod]
        public void MacWine_BuildStartInfo_WithArgumentList_PassesArgLauncherAndGameArgs()
        {
            var wine = new MacWine();
            wine.ConfigureForTest("/opt/wine/bin/wine", "/home/user/.config/XIVLauncherCN/wineprefix");

            var argLauncherPath = Path.Combine(Path.GetTempPath(), "xl", "FfxivArgLauncher", "FfxivArgLauncher.exe");
            var gameExePath = Path.Combine(Path.GetTempPath(), "FFXIVCN", "game", "ffxiv_dx11.exe");
            var workingDir = Path.GetDirectoryName(gameExePath)!;
            var launcherArgs = UnixGameRunner.BuildArgLauncherArguments(gameExePath, "//**sqex0003xyz**//");

            var startInfo = wine.BuildStartInfo(
                argLauncherPath,
                workingDir,
                launcherArgs,
                new Dictionary<string, string>());

            Assert.AreEqual("/opt/wine/bin/wine", startInfo.FileName);
            Assert.AreEqual(string.Empty, startInfo.Arguments);
            CollectionAssert.AreEqual(
                new[]
                {
                    argLauncherPath,
                    UnixGameRuntime.WindowsPath(gameExePath),
                    "//**sqex0003xyz**//"
                },
                startInfo.ArgumentList.ToArray());
            Assert.AreEqual("true", startInfo.Environment["XL_WINEONMAC"]);
            Assert.AreEqual("true", startInfo.Environment["XL_WINEONLINUX"]);
            Assert.AreEqual("0", startInfo.Environment["DOTNET_EnableWriteXorExecute"]);
        }

        [TestMethod]
        public void BuildStartInfo_WithLegacyStringArguments_PreservesDalamudFormat()
        {
            var proton = new LinuxProton();
            proton.ConfigureForTest("/opt/proton/proton", "/games/ffxiv", "/compatdata");
            var wine = new MacWine();
            wine.ConfigureForTest("/opt/wine/bin/wine", "/wineprefix");

            var injectorPath = Path.Combine(Path.GetTempPath(), "Dalamud.Injector.exe");
            var workingDir = Path.GetTempPath();
            const string dalamudArgs = "launch --mode=inject -- //**sqex**//";

            var protonInfo = proton.BuildStartInfo(injectorPath, workingDir, dalamudArgs, new Dictionary<string, string>());
            var wineInfo = wine.BuildStartInfo(injectorPath, workingDir, dalamudArgs, new Dictionary<string, string>());

            Assert.AreEqual($"run \"{UnixGameRuntime.WindowsPath(injectorPath)}\" {dalamudArgs}", protonInfo.Arguments);
            Assert.AreEqual(0, protonInfo.ArgumentList.Count);
            Assert.AreEqual($"\"{injectorPath}\" {dalamudArgs}", wineInfo.Arguments);
            Assert.AreEqual(0, wineInfo.ArgumentList.Count);
        }

        [TestMethod]
        public void ResolveArgLauncherPath_FollowsPriorityAndThrowsWhenMissing()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "xl_arglauncher_test_" + Guid.NewGuid().ToString("N"));
            var baseDir = Path.Combine(tempRoot, "base");
            var resDir = Path.Combine(tempRoot, "res");

            try
            {
                Directory.CreateDirectory(baseDir);
                Directory.CreateDirectory(resDir);

                Assert.ThrowsException<FileNotFoundException>(() =>
                    UnixGameRunner.ResolveArgLauncherPath(null, baseDir, resDir));

                var resDirect = Path.Combine(resDir, "FfxivArgLauncher.exe");
                File.WriteAllBytes(resDirect, Array.Empty<byte>());
                Assert.AreEqual(resDirect, UnixGameRunner.ResolveArgLauncherPath(null, baseDir, resDir));

                var resNested = Path.Combine(resDir, "FfxivArgLauncher", "FfxivArgLauncher.exe");
                Directory.CreateDirectory(Path.GetDirectoryName(resNested)!);
                File.WriteAllBytes(resNested, Array.Empty<byte>());
                Assert.AreEqual(resNested, UnixGameRunner.ResolveArgLauncherPath(null, baseDir, resDir));

                var baseDirect = Path.Combine(baseDir, "FfxivArgLauncher.exe");
                File.WriteAllBytes(baseDirect, Array.Empty<byte>());
                Assert.AreEqual(baseDirect, UnixGameRunner.ResolveArgLauncherPath(null, baseDir, resDir));

                var baseNested = Path.Combine(baseDir, "FfxivArgLauncher", "FfxivArgLauncher.exe");
                Directory.CreateDirectory(Path.GetDirectoryName(baseNested)!);
                File.WriteAllBytes(baseNested, Array.Empty<byte>());
                Assert.AreEqual(baseNested, UnixGameRunner.ResolveArgLauncherPath(null, baseDir, resDir));

                var explicitPath = Path.Combine(tempRoot, "custom.exe");
                File.WriteAllBytes(explicitPath, Array.Empty<byte>());
                Assert.AreEqual(explicitPath, UnixGameRunner.ResolveArgLauncherPath(explicitPath, baseDir, resDir));

                Assert.ThrowsException<FileNotFoundException>(() =>
                    UnixGameRunner.ResolveArgLauncherPath(Path.Combine(tempRoot, "missing.exe"), baseDir, resDir));
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, true);
            }
        }

        [TestMethod]
        public void UnixDalamudRunner_ApplyRuntimeEnvironment_SetsDalamudAndDotnetRootVariables()
        {
            var runtimeDir = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "xl-runtime"));
            var expectedPath = UnixGameRuntime.WindowsPath(runtimeDir.FullName);
            var env = new Dictionary<string, string>
            {
                ["DALAMUD_RUNTIME"] = "old-value",
                ["DOTNET_ROOT"] = "old-root"
            };

            UnixDalamudRunner.ApplyRuntimeEnvironment(env, runtimeDir);

            Assert.AreEqual(expectedPath, env["DALAMUD_RUNTIME"]);
            Assert.AreEqual(expectedPath, env["DOTNET_ROOT"]);
            Assert.AreEqual(expectedPath, env["DOTNET_ROOT_X64"]);
            Assert.AreEqual("0", env["DOTNET_MULTILEVEL_LOOKUP"]);
        }

        [TestMethod]
        public void UnixDalamudRunner_ApplyRuntimeEnvironment_RespectsOverrideRuntime()
        {
            var defaultRuntimeDir = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "xl-runtime-default"));

            var windowsOverrideEnv = new Dictionary<string, string>();
            UnixDalamudRunner.ApplyRuntimeEnvironment(windowsOverrideEnv, defaultRuntimeDir, "Z:/custom/runtime");
            Assert.AreEqual(@"Z:\custom\runtime", windowsOverrideEnv["DALAMUD_RUNTIME"]);
            Assert.AreEqual(@"Z:\custom\runtime", windowsOverrideEnv["DOTNET_ROOT"]);
            Assert.AreEqual(@"Z:\custom\runtime", windowsOverrideEnv["DOTNET_ROOT_X64"]);

            var hostOverridePath = "/opt/custom/runtime";
            var expectedHostPath = UnixGameRuntime.WindowsPath(hostOverridePath);
            var hostOverrideEnv = new Dictionary<string, string>();
            UnixDalamudRunner.ApplyRuntimeEnvironment(hostOverrideEnv, defaultRuntimeDir, hostOverridePath);
            Assert.AreEqual(expectedHostPath, hostOverrideEnv["DALAMUD_RUNTIME"]);
            Assert.AreEqual(expectedHostPath, hostOverrideEnv["DOTNET_ROOT"]);
            Assert.AreEqual(expectedHostPath, hostOverrideEnv["DOTNET_ROOT_X64"]);
        }

        [TestMethod]
        public void UnixGameRuntime_BuildStartInfo_StripsInheritedHostDotnetRootAndAppliesExplicitEnv()
        {
            var origRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
            var origRootX64 = Environment.GetEnvironmentVariable("DOTNET_ROOT_X64");
            var origHostPath = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");

            try
            {
                Environment.SetEnvironmentVariable("DOTNET_ROOT", "/usr/share/dotnet");
                Environment.SetEnvironmentVariable("DOTNET_ROOT_X64", "/usr/share/dotnet");
                Environment.SetEnvironmentVariable("DOTNET_HOST_PATH", "/usr/share/dotnet/dotnet");

                var proton = new LinuxProton();
                proton.ConfigureForTest("/opt/proton/proton", "/games/ffxiv", "/compatdata");
                var wine = new MacWine();
                wine.ConfigureForTest("/opt/wine/bin/wine", "/wineprefix");

                var injectorPath = Path.Combine(Path.GetTempPath(), "Dalamud.Injector.exe");
                var workingDir = Path.GetTempPath();

                var emptyEnvStartInfo = proton.BuildStartInfo(injectorPath, workingDir, "launch", new Dictionary<string, string>());
                Assert.IsFalse(emptyEnvStartInfo.Environment.ContainsKey("DOTNET_ROOT"));
                Assert.IsFalse(emptyEnvStartInfo.Environment.ContainsKey("DOTNET_ROOT_X64"));
                Assert.IsFalse(emptyEnvStartInfo.Environment.ContainsKey("DOTNET_HOST_PATH"));

                var runtimeDir = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "xl-runtime"));
                var expectedRuntimePath = UnixGameRuntime.WindowsPath(runtimeDir.FullName);
                var explicitEnv = new Dictionary<string, string>();
                UnixDalamudRunner.ApplyRuntimeEnvironment(explicitEnv, runtimeDir);

                var protonInfo = proton.BuildStartInfo(injectorPath, workingDir, "launch", explicitEnv);
                var wineInfo = wine.BuildStartInfo(injectorPath, workingDir, "launch", explicitEnv);

                foreach (var info in new[] { protonInfo, wineInfo })
                {
                    Assert.AreEqual(expectedRuntimePath, info.Environment["DALAMUD_RUNTIME"]);
                    Assert.AreEqual(expectedRuntimePath, info.Environment["DOTNET_ROOT"]);
                    Assert.AreEqual(expectedRuntimePath, info.Environment["DOTNET_ROOT_X64"]);
                    Assert.AreEqual("0", info.Environment["DOTNET_MULTILEVEL_LOOKUP"]);
                    Assert.IsFalse(info.Environment.ContainsKey("DOTNET_HOST_PATH"));
                }
            }
            finally
            {
                Environment.SetEnvironmentVariable("DOTNET_ROOT", origRoot);
                Environment.SetEnvironmentVariable("DOTNET_ROOT_X64", origRootX64);
                Environment.SetEnvironmentVariable("DOTNET_HOST_PATH", origHostPath);
            }
        }

        [TestMethod]
        public void UnixGameRuntime_ParseMatchingGamePids_MatchesMacOsWineGameAndIgnoresLaunchers()
        {
            var gameExe = new FileInfo(Path.Combine(Path.GetTempPath(), "FINAL FANTASY XIV - A Realm Reborn", "game", "ffxiv_dx11.exe"));
            var psOutput = string.Join("\n", new[]
            {
                @" 1001 Dalamud.Injector.exe launch --mode=entrypoint --game=Z:\Users\alice\Games\FINAL FANTASY XIV - A Realm Reborn\game\ffxiv_dx11.exe",
                @" 1002 /Users/alice/Library/Application Support/XIVLauncherCN/wine/WS12WineSikarugir11.0_1/bin/wine /Users/alice/FfxivArgLauncher.exe Z:\Users\alice\Games\FINAL FANTASY XIV - A Realm Reborn\game\ffxiv_dx11.exe //**sqex**//",
                @" 1003 Z:\Applications\XIVLauncher\FfxivArgLauncher.exe Z:\Users\alice\Games\FINAL FANTASY XIV - A Realm Reborn\game\ffxiv_dx11.exe //**sqex**//",
                @" 1004 /usr/bin/tail /Users/alice/Games/FINAL FANTASY XIV - A Realm Reborn/game/ffxiv_dx11.exe",
                @" 2001 Z:\Users\alice\Games\FINAL FANTASY XIV - A Realm Reborn\game\ffxiv_dx11.exe //**sqex**//",
                @" 2002 C:\SquareEnix\FFXIV\game\ffxiv_dx11.exe //**sqex**//",
                @" 2003 /Users/alice/Library/Application Support/XIVLauncherCN/wine/WS12WineSikarugir11.0_1/bin/wine64-preloader Z:\Users\alice\Games\FINAL FANTASY XIV - A Realm Reborn\game\ffxiv_dx11.exe //**sqex**//",
                @" 2004 ffxiv_dx11.exe //**sqex**//",
                $" 2005 \"{UnixGameRuntime.WindowsPath(gameExe.FullName)}\" //**sqex**//"
            });

            var pids = UnixGameRuntime.ParseMatchingGamePids(psOutput, gameExe);

            CollectionAssert.AreEqual(new[] { 2001, 2002, 2003, 2004, 2005 }, pids.ToArray());
        }

        [TestMethod]
        public void MacWine_BuildStartInfo_SetsDefaultDllOverridesAndPreservesExisting()
        {
            var origOverrides = Environment.GetEnvironmentVariable("WINEDLLOVERRIDES");
            try
            {
                var wine = new MacWine();
                wine.ConfigureForTest("/opt/wine/bin/wine", "/wineprefix");
                var exePath = Path.Combine(Path.GetTempPath(), "ffxiv_dx11.exe");

                Environment.SetEnvironmentVariable("WINEDLLOVERRIDES", null);
                var defaultInfo = wine.BuildStartInfo(exePath, Path.GetTempPath(), Array.Empty<string>(), new Dictionary<string, string>());
                Assert.AreEqual(MacWine.DefaultDllOverrides, defaultInfo.Environment["WINEDLLOVERRIDES"]);

                Environment.SetEnvironmentVariable("WINEDLLOVERRIDES", "d3d11=b");
                var mergedInfo = wine.BuildStartInfo(exePath, Path.GetTempPath(), Array.Empty<string>(), new Dictionary<string, string>());
                Assert.AreEqual($"{MacWine.DefaultDllOverrides};d3d11=b", mergedInfo.Environment["WINEDLLOVERRIDES"]);
            }
            finally
            {
                Environment.SetEnvironmentVariable("WINEDLLOVERRIDES", origOverrides);
            }
        }

        [TestMethod]
        public void MacWine_BuildStartInfo_AppliesDxmtMetalFxAndFrameRateConfig()
        {
            var origDxmtConfig = Environment.GetEnvironmentVariable("DXMT_CONFIG");
            try
            {
                var wine = new MacWine();
                wine.ConfigureForTest("/opt/wine/bin/wine", "/wineprefix");
                var exePath = Path.Combine(Path.GetTempPath(), "ffxiv_dx11.exe");

                Environment.SetEnvironmentVariable("DXMT_CONFIG", null);

                var defaultInfo = wine.BuildStartInfo(exePath, Path.GetTempPath(), Array.Empty<string>(), new Dictionary<string, string>());
                Assert.AreEqual("0", defaultInfo.Environment["DXMT_METALFX_SPATIAL_SWAPCHAIN"]);
                Assert.IsFalse(defaultInfo.Environment.ContainsKey("DXMT_CONFIG"));

                wine.ConfigureMacDxmt(new MacDxmtOptions(MetalFxSpatialEnabled: true, MetalFxSpatialUpscaleFactor: 2.0, MaxFrameRate: 60));
                var enabledInfo = wine.BuildStartInfo(exePath, Path.GetTempPath(), Array.Empty<string>(), new Dictionary<string, string>());
                Assert.AreEqual("1", enabledInfo.Environment["DXMT_METALFX_SPATIAL_SWAPCHAIN"]);
                Assert.AreEqual("d3d11.metalSpatialUpscaleFactor=2.0;d3d11.preferredMaxFrameRate=60;", enabledInfo.Environment["DXMT_CONFIG"]);

                wine.ConfigureMacDxmt(new MacDxmtOptions(MetalFxSpatialEnabled: false, MetalFxSpatialUpscaleFactor: 1.5, MaxFrameRate: 90));
                var fpsOnlyInfo = wine.BuildStartInfo(exePath, Path.GetTempPath(), Array.Empty<string>(), new Dictionary<string, string>());
                Assert.AreEqual("0", fpsOnlyInfo.Environment["DXMT_METALFX_SPATIAL_SWAPCHAIN"]);
                Assert.AreEqual("d3d11.preferredMaxFrameRate=90;", fpsOnlyInfo.Environment["DXMT_CONFIG"]);

                Environment.SetEnvironmentVariable("DXMT_CONFIG", "dxgi.deferSurfaceCreation=True;");
                wine.ConfigureMacDxmt(new MacDxmtOptions(MetalFxSpatialEnabled: true, MetalFxSpatialUpscaleFactor: 1.33, MaxFrameRate: 0));
                var mergedInfo = wine.BuildStartInfo(exePath, Path.GetTempPath(), Array.Empty<string>(), new Dictionary<string, string>());
                Assert.AreEqual("1", mergedInfo.Environment["DXMT_METALFX_SPATIAL_SWAPCHAIN"]);
                Assert.AreEqual("dxgi.deferSurfaceCreation=True;d3d11.metalSpatialUpscaleFactor=1.33;", mergedInfo.Environment["DXMT_CONFIG"]);
            }
            finally
            {
                Environment.SetEnvironmentVariable("DXMT_CONFIG", origDxmtConfig);
            }
        }
    }
}