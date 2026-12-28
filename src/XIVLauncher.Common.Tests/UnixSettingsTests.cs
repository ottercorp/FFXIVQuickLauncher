using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using XIVLauncher.Common.PlatformAbstractions;
using XIVLauncher.Common.Unix.Compatibility;

namespace XIVLauncher.Common.Tests
{
    [TestClass]
    public class UnixSettingsTests
    {
        [TestMethod]
        public void MacOptionsSurviveNormalization()
        {
            var wine = new MacWine();
            wine.ConfigureForTest(Path.Combine(Path.GetTempPath(), "wine"), Path.GetTempPath());
            var options = new MacDxmtOptions(MetalFxSpatialUpscaleFactor: 10, RetinaMode: true, MetalHud: true, MSync: false);
            Assert.AreEqual(true, MacWine.NormalizeDxmtOptions(options).RetinaMode);
            wine.ConfigureMacDxmt(options);
            var info = wine.BuildStartInfo("game.exe", Path.GetTempPath(), "", new Dictionary<string, string>());
            Assert.AreEqual("0", info.Environment["WINEMSYNC"]);
            Assert.AreEqual("1", info.Environment["MTL_HUD_ENABLED"]);
            Assert.IsNull(new MacDxmtOptions().RetinaMode);
        }

        [TestMethod]
        public void RetinaMatchesOnlyMacDriver()
        {
            var lines = new[] { @"[Software\\Wine\\Mac Driver] 123", "\"RetinaMode\"=\"y\"", "[Other]", "\"RetinaMode\"=\"n\"" };
            Assert.IsTrue(MacWine.HasRetinaValue(lines, "y"));
            Assert.IsFalse(MacWine.HasRetinaValue(lines, "n"));
        }

        [TestMethod]
        public void EnvironmentIsLiteralAndScopedToLaunch()
        {
            var wine = new MacWine();
            wine.ConfigureForTest(Path.Combine(Path.GetTempPath(), "wine"), Path.GetTempPath());
            wine.ConfigureEnvironment("-all", "TEST_VAR=a=b $HOME\r\n\nEMPTY=");
            var info = wine.BuildStartInfo("game.exe", Path.GetTempPath(), "", new Dictionary<string, string>());
            Assert.AreEqual("-all", info.Environment["WINEDEBUG"]);
            Assert.AreEqual("a=b $HOME", info.Environment["TEST_VAR"]);
            Assert.AreEqual("", info.Environment["EMPTY"]);
            Assert.IsFalse(wine.CreateRegExeStartInfo(new[] { "query" }).Environment.TryGetValue("TEST_VAR", out var toolValue) && toolValue == "a=b $HOME");
        }

        [TestMethod]
        public void RejectInvalidOrReservedEnvironment()
        {
            foreach (var bad in new[] { "A=2", "1A=2", "B", "WINEPREFIX=/tmp", "STEAM_COMPAT_DATA_PATH=x", "DOTNET_ROOT=x" })
            {
                Assert.IsFalse(UnixLaunchEnvironment.TryParse(null, "A=1\n" + bad, out _, out var line));
                Assert.AreEqual(2, line);
            }
        }

        [TestMethod]
        public void PrefixBackupPreservesFilesAndCacheCleanupIsGameSpecific()
        {
            var root = Directory.CreateTempSubdirectory();
            try
            {
                var prefix = root.CreateSubdirectory("wineprefix");
                File.WriteAllText(Path.Combine(prefix.FullName, "user.reg"), "keep");
                var backup = UnixGameRuntime.MoveToBackup(prefix.FullName);
                Assert.IsFalse(Directory.Exists(prefix.FullName));
                Assert.AreEqual("keep", File.ReadAllText(Path.Combine(backup, "user.reg")));

                var dxmt = root.CreateSubdirectory("dxmt");
                var cache = dxmt.CreateSubdirectory("ffxiv_dx11.exe");
                var other = dxmt.CreateSubdirectory("other.exe");
                UnixGameRuntime.ClearDxmtCache(root.FullName);
                Assert.IsFalse(Directory.Exists(cache.FullName));
                Assert.IsTrue(Directory.Exists(other.FullName));
            }
            finally
            {
                root.Delete(true);
            }
        }

        [TestMethod]
        public void MaintenanceRefusesSymlinks()
        {
            if (OperatingSystem.IsWindows())
                return;
            var root = Directory.CreateTempSubdirectory();
            try
            {
                var target = root.CreateSubdirectory("target");
                var game = target.CreateSubdirectory("ffxiv_dx11.exe");
                var link = Directory.CreateSymbolicLink(Path.Combine(root.FullName, "dxmt"), target.FullName);
                Assert.ThrowsException<IOException>(() => UnixGameRuntime.ClearDxmtCache(root.FullName));
                Assert.ThrowsException<IOException>(() => UnixGameRuntime.MoveToBackup(link.FullName));
                Assert.IsTrue(Directory.Exists(game.FullName));
            }
            finally
            {
                root.Delete(true);
            }
        }
    }
}
