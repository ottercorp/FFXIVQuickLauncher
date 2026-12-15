using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SharpCompress.Common;
using XIVLauncher.Common.Util;

namespace XIVLauncher.Common.Tests
{
    [TestClass]
    public class PlatformHelpersTests
    {
        private const string Sample7zBase64 =
            "N3q8ryccAAOa1Ro0FwAAAAAAAABqAAAAAAAAAFzgRGwAMhhJ2pPlIQSFZN1Fh0iW8///o8gAAAEEBgABCRcABwsBAAEjAwEBBV0AAIAADAwACAoB9uSp5wAABQERFQBoAGUAbABsAG8ALgB0AHgAdAAAABQKAQAtEieriYzdARIKAQAW6yariYzdARMKAQAtEieriYzdARUGAQAggLaBAAA=";

        [TestMethod]
        public void Un7za_RaisesDefaultLzmaDictionaryLimitsAndExtractsArchive()
        {
            var originalLzma = DictionarySizeLimits.Lzma;
            var originalLzma2 = DictionarySizeLimits.Lzma2;
            var tempRoot = Path.Combine(Path.GetTempPath(), "xl_un7za_test_" + Guid.NewGuid().ToString("N"));

            try
            {
                DictionarySizeLimits.Lzma = 64L * 1024 * 1024;
                DictionarySizeLimits.Lzma2 = 64L * 1024 * 1024;

                var extractDir = Path.Combine(tempRoot, "out");
                var archivePath = Path.Combine(tempRoot, "sample.7z");
                Directory.CreateDirectory(extractDir);
                File.WriteAllBytes(archivePath, Convert.FromBase64String(Sample7zBase64));

                PlatformHelpers.Un7za(archivePath, extractDir);

                Assert.IsTrue(DictionarySizeLimits.Lzma >= 512L * 1024 * 1024);
                Assert.IsTrue(DictionarySizeLimits.Lzma2 >= 512L * 1024 * 1024);
                var extractedFile = Path.Combine(extractDir, "hello.txt");
                Assert.IsTrue(File.Exists(extractedFile));
                Assert.AreEqual("dalamud-test", File.ReadAllText(extractedFile));
            }
            finally
            {
                DictionarySizeLimits.Lzma = originalLzma;
                DictionarySizeLimits.Lzma2 = originalLzma2;
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, true);
            }
        }

        [TestMethod]
        public void Un7za_DoesNotLowerHigherLzmaDictionaryLimits()
        {
            var originalLzma = DictionarySizeLimits.Lzma;
            var originalLzma2 = DictionarySizeLimits.Lzma2;
            var tempRoot = Path.Combine(Path.GetTempPath(), "xl_un7za_test_" + Guid.NewGuid().ToString("N"));
            const long higherLimit = 1024L * 1024 * 1024;

            try
            {
                DictionarySizeLimits.Lzma = higherLimit;
                DictionarySizeLimits.Lzma2 = higherLimit;

                var extractDir = Path.Combine(tempRoot, "out");
                var archivePath = Path.Combine(tempRoot, "sample.7z");
                Directory.CreateDirectory(extractDir);
                File.WriteAllBytes(archivePath, Convert.FromBase64String(Sample7zBase64));

                PlatformHelpers.Un7za(archivePath, extractDir);

                Assert.AreEqual(higherLimit, DictionarySizeLimits.Lzma);
                Assert.AreEqual(higherLimit, DictionarySizeLimits.Lzma2);
            }
            finally
            {
                DictionarySizeLimits.Lzma = originalLzma;
                DictionarySizeLimits.Lzma2 = originalLzma2;
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, true);
            }
        }
    }
}
