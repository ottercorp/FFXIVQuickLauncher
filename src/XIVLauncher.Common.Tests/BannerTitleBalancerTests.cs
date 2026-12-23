using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using XIVLauncher.Common.Util;

namespace XIVLauncher.Common.Tests
{
    [TestClass]
    public class BannerTitleBalancerTests
    {
        // 模拟等宽/中文字符宽度的测量器：中文全角 12px，ASCII 半角 6.5px
        private static double MeasureMockWidth(string text)
        {
            var width = 0.0;
            foreach (var ch in text)
            {
                width += ch <= 0x7F ? 6.5 : 12.0;
            }

            return width;
        }

        [TestMethod]
        public void FormatBalancedTwoLines_SingleLineFits_DoesNotInsertNewline()
        {
            const string title = "金碟游乐场庆典开启";
            var result = BannerTitleBalancer.FormatBalancedTwoLines(title, maxLineWidth: 196.0, MeasureMockWidth);

            Assert.AreEqual(title, result);
            Assert.IsFalse(result.Contains('\n'));
        }

        [TestMethod]
        public void FormatBalancedTwoLines_TwoLineTitle_BalancesAndKeepsSecondLineLongerOrEqual()
        {
            const string title = "最终幻想十四七点四版本全新大型更新正式上线";
            var result = BannerTitleBalancer.FormatBalancedTwoLines(title, maxLineWidth: 196.0, MeasureMockWidth);

            var lines = result.Split('\n');
            Assert.AreEqual(2, lines.Length);

            var w1 = MeasureMockWidth(lines[0]);
            var w2 = MeasureMockWidth(lines[1]);

            Assert.IsTrue(w1 <= 196.0, $"第一行宽度 {w1} 超过上限");
            Assert.IsTrue(w2 <= 196.0, $"第二行宽度 {w2} 超过上限");
            Assert.IsTrue(w2 >= w1, $"第二行宽度 ({w2}) 应大于或等于第一行 ({w1})，实际为：{lines[0]} / {lines[1]}");
            Assert.IsTrue(w2 - w1 <= 12.0, $"两行长度差异过大：{lines[0]} / {lines[1]}");
        }

        [TestMethod]
        public void FormatBalancedTwoLines_RespectsVersionAndPunctuationBoundaries()
        {
            const string title = "《最终幻想14》7.4版本专题站正式上线";
            var result = BannerTitleBalancer.FormatBalancedTwoLines(title, maxLineWidth: 196.0, MeasureMockWidth);

            var lines = result.Split('\n');
            Assert.AreEqual(2, lines.Length);

            var w1 = MeasureMockWidth(lines[0]);
            var w2 = MeasureMockWidth(lines[1]);

            Assert.IsTrue(w2 >= w1, $"第二行宽度 ({w2}) 应 >= 第一行 ({w1})，实际：{lines[0]} / {lines[1]}");
            Assert.IsFalse(lines[0].EndsWith("7.", StringComparison.Ordinal), "不应从版本号中间截断");
            Assert.IsFalse(lines[0].EndsWith("《", StringComparison.Ordinal), "行尾不应保留孤立左书名号");
            Assert.IsFalse(lines[1].StartsWith("》", StringComparison.Ordinal), "行首不应出现右书名号");
        }

        [TestMethod]
        public void FormatBalancedTwoLines_LongOverflowTitle_ReturnsNormalizedForEllipsis()
        {
            const string title = "这是一条非常非常非常长的公告标题内容用来测试超出两行显示上限时保持自然换行与末尾省略号截断的行为";
            var result = BannerTitleBalancer.FormatBalancedTwoLines(title, maxLineWidth: 196.0, MeasureMockWidth);

            Assert.IsFalse(result.Contains('\n'));
            Assert.AreEqual(title, result);
        }
    }
}
