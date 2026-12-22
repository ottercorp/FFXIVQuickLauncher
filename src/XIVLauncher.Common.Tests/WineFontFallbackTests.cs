using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using XIVLauncher.Common.Unix.Compatibility;

namespace XIVLauncher.Common.Tests
{
    [TestClass]
    public class WineFontFallbackTests
    {
        [TestMethod]
        public void ParseTahomaEntries_ExtractsMultiStringFromRegQueryOutput()
        {
            var output = "\r\nHKEY_LOCAL_MACHINE\\Software\\Microsoft\\Windows NT\\CurrentVersion\\FontLink\\SystemLink\r\n"
                         + "    Tahoma    REG_MULTI_SZ    MSGOTHIC.TTC,MS UI Gothic\\0SIMSUN.TTC,SimSun\\0XIVLauncherCJKFallback.ttf,Arial Unicode MS\\0\r\n\r\n";

            CollectionAssert.AreEqual(
                new[]
                {
                    "MSGOTHIC.TTC,MS UI Gothic",
                    "SIMSUN.TTC,SimSun",
                    "XIVLauncherCJKFallback.ttf,Arial Unicode MS"
                },
                WineFontFallback.ParseTahomaEntries(output).ToArray());
        }

        [TestMethod]
        public void MergeTahomaEntries_AppendsFallbackAndReplacesStaleFallbackEntry()
        {
            var merged = WineFontFallback.MergeTahomaEntries(
                new[]
                {
                    "SIMSUN.TTC,SimSun",
                    "XIVLauncherCJKFallback.otf,Old Family",
                    "simsun.ttc,SimSun",
                    "Arial Unicode.ttf,Arial Unicode MS"
                },
                new WineFontFallbackEntry("XIVLauncherCJKFallback.ttf", "Arial Unicode MS"));

            CollectionAssert.AreEqual(
                new[]
                {
                    "SIMSUN.TTC,SimSun",
                    "Arial Unicode.ttf,Arial Unicode MS",
                    "XIVLauncherCJKFallback.ttf,Arial Unicode MS"
                },
                merged.ToArray());
        }

        [TestMethod]
        public void HasUsableFallback_MatchesBundledFontFileCaseInsensitively()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "xl_font_fallback_test_" + Guid.NewGuid().ToString("N"));
            var fontsDir = Path.Combine(tempRoot, "drive_c", "windows", "Fonts");

            try
            {
                Directory.CreateDirectory(fontsDir);
                File.WriteAllText(Path.Combine(tempRoot, "system.reg"),
                    "[Software\\\\Microsoft\\\\Windows NT\\\\CurrentVersion\\\\FontLink\\\\SystemLink] 1797966973\r\n"
                    + "\"Tahoma\"=str(7):\"MSGOTHIC.TTC,MS UI Gothic\\0SIMSUN.TTC,SimSun\\0SEGUISYM.TTF,Segoe UI Symbol\\0\"\r\n");

                Assert.IsFalse(WineFontFallback.HasUsableFallback(tempRoot));

                File.WriteAllBytes(Path.Combine(fontsDir, "simsun.ttc"), Array.Empty<byte>());
                Assert.IsTrue(WineFontFallback.HasUsableFallback(tempRoot));

                File.Delete(Path.Combine(fontsDir, "simsun.ttc"));
                File.WriteAllBytes(Path.Combine(fontsDir, "XIVLauncherCJKFallback.ttf"), Array.Empty<byte>());
                File.WriteAllText(Path.Combine(tempRoot, "system.reg"),
                    "[Software\\\\Microsoft\\\\Windows NT\\\\CurrentVersion\\\\FontLink\\\\SystemLink] 1797966973\r\n"
                    + "\"Tahoma\"=str(7):\"XIVLauncherCJKFallback.ttf,Arial Unicode MS\\0\"\r\n");
                Assert.IsTrue(WineFontFallback.HasUsableFallback(tempRoot));
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, true);
            }
        }

        [TestMethod]
        public void BuildRegExeStartInfo_UsesRuntimeWrapperAndEnvironment()
        {
            var wine = new MacWine();
            wine.ConfigureForTest("/opt/wine/bin/wine", "/tmp/xl-wine-prefix");
            var wineInfo = wine.CreateRegExeStartInfo(new[] { "query", "key" });
            Assert.AreEqual("/opt/wine/bin/wine", wineInfo.FileName);
            CollectionAssert.AreEqual(new[] { "reg.exe", "query", "key" }, wineInfo.ArgumentList.ToArray());
            Assert.AreEqual("/tmp/xl-wine-prefix", wineInfo.Environment["WINEPREFIX"]);

            var proton = new LinuxProton();
            proton.ConfigureForTest("/opt/proton/proton", "/games/ffxiv", "/tmp/xl-compatdata");
            var protonInfo = proton.CreateRegExeStartInfo(new[] { "query", "key" });
            Assert.AreEqual("/opt/proton/proton", protonInfo.FileName);
            CollectionAssert.AreEqual(
                new[] { "run", @"C:\windows\system32\reg.exe", "query", "key" },
                protonInfo.ArgumentList.ToArray());
            Assert.AreEqual("/tmp/xl-compatdata", protonInfo.Environment["STEAM_COMPAT_DATA_PATH"]);
        }
    }
}
