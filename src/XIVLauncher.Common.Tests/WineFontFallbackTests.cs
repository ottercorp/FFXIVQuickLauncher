using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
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
        public void NeedsFontSmoothingFix_ReadsClearTypeFromDesktopSection()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "xl_font_smoothing_test_" + Guid.NewGuid().ToString("N"));

            try
            {
                Directory.CreateDirectory(tempRoot);
                var userReg = Path.Combine(tempRoot, "user.reg");

                Assert.IsTrue(WineFontFallback.NeedsFontSmoothingFix(tempRoot));

                File.WriteAllText(userReg,
                    "[Control Panel\\\\Desktop] 1797968420\r\n"
                    + "\"FontSmoothing\"=\"2\"\r\n"
                    + "\"FontSmoothingType\"=dword:00000001\r\n");
                Assert.IsTrue(WineFontFallback.NeedsFontSmoothingFix(tempRoot));

                File.WriteAllText(userReg,
                    "[Control Panel\\\\Desktop] 1797968420\r\n"
                    + "\"FontSmoothingType\"=DWORD:00000002\r\n");
                Assert.IsFalse(WineFontFallback.NeedsFontSmoothingFix(tempRoot));

                File.WriteAllText(userReg,
                    "[Control Panel\\\\Desktop\\\\WindowMetrics] 1797968420\r\n"
                    + "\"FontSmoothingType\"=dword:00000002\r\n");
                Assert.IsTrue(WineFontFallback.NeedsFontSmoothingFix(tempRoot));
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, true);
            }
        }

        [TestMethod]
        public async Task EnsureAsync_EnablesClearTypeWhenNeededAndSkipsWhenConfigured()
        {
            if (OperatingSystem.IsWindows())
                return;

            var tempRoot = Path.Combine(Path.GetTempPath(), "xl_font_ensure_test_" + Guid.NewGuid().ToString("N"));
            var fontsDir = Path.Combine(tempRoot, "drive_c", "windows", "Fonts");

            try
            {
                Directory.CreateDirectory(fontsDir);
                File.WriteAllBytes(Path.Combine(fontsDir, "XIVLauncherCJKFallback.ttf"), Array.Empty<byte>());
                File.WriteAllText(Path.Combine(tempRoot, "system.reg"),
                    "[Software\\\\Microsoft\\\\Windows NT\\\\CurrentVersion\\\\FontLink\\\\SystemLink] 1797966973\r\n"
                    + "\"Tahoma\"=str(7):\"XIVLauncherCJKFallback.ttf,Arial Unicode MS\\0\"\r\n");
                var userReg = Path.Combine(tempRoot, "user.reg");
                File.WriteAllText(userReg,
                    "[Control Panel\\\\Desktop] 1797968420\r\n"
                    + "\"FontSmoothingType\"=dword:00000001\r\n");

                var callsLog = Path.Combine(tempRoot, "calls.log");
                var script = Path.Combine(tempRoot, "fake-reg.sh");
                File.WriteAllText(script,
                    "#!/bin/sh\n"
                    + "printf '%s\\n' \"$@\" >> '" + callsLog + "'\n");
                File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

                var messages = new List<string>();
                ProcessStartInfo CreateFakeReg(IReadOnlyList<string> arguments)
                {
                    var info = new ProcessStartInfo(script);
                    foreach (var argument in arguments)
                        info.ArgumentList.Add(argument);
                    return info;
                }

                await WineFontFallback.EnsureAsync(tempRoot, CreateFakeReg, messages.Add);

                CollectionAssert.AreEqual(
                    new[] { "正在配置 Wine 运行环境，首次需要 20 秒左右" },
                    messages.ToArray());
                CollectionAssert.AreEqual(
                    new[]
                    {
                        "add", @"HKCU\Control Panel\Desktop", "/v", "FontSmoothingType",
                        "/t", "REG_DWORD", "/d", "2", "/f"
                    },
                    File.ReadAllLines(callsLog));

                File.WriteAllText(userReg,
                    "[Control Panel\\\\Desktop] 1797968420\r\n"
                    + "\"FontSmoothingType\"=dword:00000002\r\n");
                File.Delete(callsLog);
                messages.Clear();

                await WineFontFallback.EnsureAsync(tempRoot, CreateFakeReg, messages.Add);
                Assert.AreEqual(0, messages.Count);
                Assert.IsFalse(File.Exists(callsLog));

                File.Delete(Path.Combine(tempRoot, "system.reg"));
                await WineFontFallback.EnsureAsync(tempRoot, CreateFakeReg, messages.Add, ensureCjkFallback: false);
                Assert.AreEqual(0, messages.Count);
                Assert.IsFalse(File.Exists(callsLog));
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
            Assert.AreEqual("zh_CN.UTF-8", wineInfo.Environment["LANG"]);

            var proton = new LinuxProton();
            proton.ConfigureForTest("/opt/proton/proton", "/games/ffxiv", "/tmp/xl-compatdata");
            var protonInfo = proton.CreateRegExeStartInfo(new[] { "query", "key" });
            Assert.AreEqual("/opt/proton/proton", protonInfo.FileName);
            CollectionAssert.AreEqual(
                new[] { "run", @"C:\windows\system32\reg.exe", "query", "key" },
                protonInfo.ArgumentList.ToArray());
            Assert.AreEqual("/tmp/xl-compatdata", protonInfo.Environment["STEAM_COMPAT_DATA_PATH"]);
        }

        [TestMethod]
        public void NeedsZhCnLocaleFix_ChecksCodePageAndDefaultLanguage()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "xl_locale_test_" + Guid.NewGuid().ToString("N"));

            try
            {
                Directory.CreateDirectory(tempRoot);
                var systemReg = Path.Combine(tempRoot, "system.reg");

                Assert.IsTrue(WineFontFallback.NeedsZhCnLocaleFix(tempRoot));

                File.WriteAllText(systemReg,
                    "[System\\\\ControlSet001\\\\Control\\\\Nls\\\\Codepage] 1797356475\r\n"
                    + "\"ACP\"=\"1252\"\r\n\"MACCP\"=\"10000\"\r\n\"OEMCP\"=\"437\"\r\n"
                    + "[System\\\\ControlSet001\\\\Control\\\\Nls\\\\Language] 1797356477\r\n"
                    + "\"Default\"=\"0409\"\r\n");
                Assert.IsTrue(WineFontFallback.NeedsZhCnLocaleFix(tempRoot));

                File.WriteAllText(systemReg,
                    "[System\\\\ControlSet001\\\\Control\\\\Nls\\\\Codepage] 1797356475\r\n"
                    + "\"ACP\"=\"936\"\r\n\"MACCP\"=\"10008\"\r\n\"OEMCP\"=\"936\"\r\n"
                    + "[System\\\\ControlSet001\\\\Control\\\\Nls\\\\Language] 1797356477\r\n"
                    + "\"Default\"=\"0804\"\r\n");
                Assert.IsFalse(WineFontFallback.NeedsZhCnLocaleFix(tempRoot));
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, true);
            }
        }

        [TestMethod]
        public async Task EnsureAsync_ConfiguresZhCnLocaleBeforeReCheckingFontFallback()
        {
            if (OperatingSystem.IsWindows())
                return;

            var tempRoot = Path.Combine(Path.GetTempPath(), "xl_locale_ensure_test_" + Guid.NewGuid().ToString("N"));
            var fontsDir = Path.Combine(tempRoot, "drive_c", "windows", "Fonts");

            try
            {
                Directory.CreateDirectory(fontsDir);
                File.WriteAllBytes(Path.Combine(fontsDir, "XIVLauncherCJKFallback.ttf"), Array.Empty<byte>());
                var systemReg = Path.Combine(tempRoot, "system.reg");
                File.WriteAllText(systemReg,
                    "[Software\\\\Microsoft\\\\Windows NT\\\\CurrentVersion\\\\FontLink\\\\SystemLink] 1797966973\r\n"
                    + "\"Tahoma\"=str(7):\"XIVLauncherCJKFallback.ttf,Arial Unicode MS\\0\"\r\n"
                    + "[System\\\\ControlSet001\\\\Control\\\\Nls\\\\Codepage] 1797356475\r\n"
                    + "\"ACP\"=\"1252\"\r\n\"MACCP\"=\"10000\"\r\n\"OEMCP\"=\"437\"\r\n"
                    + "[System\\\\ControlSet001\\\\Control\\\\Nls\\\\Language] 1797356477\r\n"
                    + "\"Default\"=\"0409\"\r\n");
                File.WriteAllText(Path.Combine(tempRoot, "user.reg"),
                    "[Control Panel\\\\Desktop] 1797968420\r\n"
                    + "\"FontSmoothingType\"=dword:00000002\r\n");

                var callsLog = Path.Combine(tempRoot, "calls.log");
                var script = Path.Combine(tempRoot, "fake-reg.sh");
                File.WriteAllText(script,
                    "#!/bin/sh\n"
                    + "printf '%s|' \"$@\" >> '" + callsLog + "'\n"
                    + "printf '\\n' >> '" + callsLog + "'\n");
                File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

                ProcessStartInfo CreateFakeReg(IReadOnlyList<string> arguments)
                {
                    var info = new ProcessStartInfo(script);
                    foreach (var argument in arguments)
                        info.ArgumentList.Add(argument);
                    return info;
                }

                await WineFontFallback.EnsureAsync(tempRoot, CreateFakeReg, ensureCjkFallback: true, ensureZhCnLocale: true);

                var calls = File.ReadAllLines(callsLog);
                CollectionAssert.AreEqual(
                    new[]
                    {
                        @"add|HKLM\System\CurrentControlSet\Control\Nls\CodePage|/v|ACP|/t|REG_SZ|/d|936|/f|",
                        @"add|HKLM\System\CurrentControlSet\Control\Nls\CodePage|/v|OEMCP|/t|REG_SZ|/d|936|/f|",
                        @"add|HKLM\System\CurrentControlSet\Control\Nls\CodePage|/v|MACCP|/t|REG_SZ|/d|10008|/f|",
                        @"add|HKLM\System\CurrentControlSet\Control\Nls\Language|/v|Default|/t|REG_SZ|/d|0804|/f|",
                    },
                    calls);
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, true);
            }
        }
    }
}
