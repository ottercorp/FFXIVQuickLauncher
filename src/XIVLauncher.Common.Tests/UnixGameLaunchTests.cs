using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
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
    }
}