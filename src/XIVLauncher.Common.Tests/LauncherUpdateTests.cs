using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using XIVLauncher.Common.Unix;

namespace XIVLauncher.Common.Tests
{
    [TestClass]
    public class LauncherUpdateTests
    {
        private const string Linux = "XIVLauncherCN-linux-x64.tar.gz";

        [TestMethod]
        public void Select_OrdersNumericPreviewsAndStableRevisionsWithoutDowngrading()
        {
            var releases = JsonSerializer.SerializeToElement(new[]
            {
                Release("6.9.0-1-preview.10"), Release("6.9.0-1-preview.9"), Release("6.9.0-0")
            });

            Assert.AreEqual("6.9.0-1-preview.10", LauncherRelease.Select(releases, "6.9.0-0", Linux, true)?.Tag);
            Assert.AreEqual("6.9.0-0", LauncherRelease.Select(releases, "6.9.0-0-preview.13", Linux, false)?.Tag);
            Assert.IsNull(LauncherRelease.Select(releases, "6.9.0-1", Linux, true));
        }

        [TestMethod]
        public void Select_RequiresPublishedPlatformAssetWithChecksum()
        {
            var releases = JsonSerializer.SerializeToElement(new[]
            {
                Release("6.9.0-3", draft: true), Release("6.9.0-2", hash: false),
                Release("6.9.0-1", "XIVLauncherCN-macos-arm64.dmg")
            });

            Assert.IsNull(LauncherRelease.Select(releases, "6.9.0-0", Linux, true));
        }

        private static object Release(string tag, string name = Linux, bool draft = false, bool hash = true) => new
        {
            tag_name = tag, draft, prerelease = true,
            assets = new[] { new
            {
                name,
                browser_download_url = $"https://github.com/ottercorp/FFXIVQuickLauncher/releases/download/{tag}/{name}",
                digest = hash ? "sha256:" + new string('a', 64) : null,
            } }
        };
    }
}
