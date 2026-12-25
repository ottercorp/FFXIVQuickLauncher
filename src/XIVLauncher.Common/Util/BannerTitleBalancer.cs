#nullable enable

using System;
using System.Text;

namespace XIVLauncher.Common.Util
{
    /// <summary>
    /// 现代模式右下角轮播横幅两行标题平衡换行工具：
    /// 单行可容纳时保持单行；需要两行展示时优先在自然断行点切分，
    /// 使两行宽度尽量接近，并在存在差异时保证第二行宽于或等于第一行。
    /// </summary>
    public static class BannerTitleBalancer
    {
        private const double WidthEpsilon = 0.01;

        /// <summary>
        /// 按给定行宽上限与宽度测量函数，将标题格式化为平衡的两行文本（单行可放下或超出两行时不强行插入换行）。
        /// </summary>
        public static string FormatBalancedTwoLines(
            string? title,
            double maxLineWidth,
            Func<string, double> measureWidth)
        {
            if (measureWidth == null)
                throw new ArgumentNullException(nameof(measureWidth));

            var normalized = NormalizeSingleLine(title);
            if (normalized.Length <= 1 || maxLineWidth <= 0)
                return normalized;

            // 单行完整容纳时直接原样返回
            if (measureWidth(normalized) <= maxLineWidth + WidthEpsilon)
                return normalized;

            string? bestTier1 = null;
            var bestTier1Diff = double.PositiveInfinity;

            string? bestTier2 = null;
            var bestTier2Diff = double.PositiveInfinity;

            string? bestTier3 = null;
            var bestTier3Diff = double.PositiveInfinity;

            string? bestTier4 = null;
            var bestTier4Diff = double.PositiveInfinity;

            for (var i = 1; i < normalized.Length; i++)
            {
                // 避免撕裂代理对字符（如 Emoji 或扩展汉字）
                if (char.IsHighSurrogate(normalized[i - 1]) && char.IsLowSurrogate(normalized[i]))
                    continue;

                var line1 = normalized.Substring(0, i).TrimEnd();
                var line2 = normalized.Substring(i).TrimStart();
                if (line1.Length == 0 || line2.Length == 0)
                    continue;

                var w1 = measureWidth(line1);
                if (w1 > maxLineWidth + WidthEpsilon)
                    break;

                var w2 = measureWidth(line2);
                if (w2 > maxLineWidth + WidthEpsilon)
                    continue;

                var isNatural = IsNaturalBreak(normalized, i, line1, line2);
                var secondLineLongerOrEqual = w2 + WidthEpsilon >= w1;
                var candidate = string.Concat(line1, "\n", line2);

                if (secondLineLongerOrEqual)
                {
                    var diff = Math.Max(0.0, w2 - w1);
                    if (isNatural)
                    {
                        if (diff < bestTier1Diff)
                        {
                            bestTier1Diff = diff;
                            bestTier1 = candidate;
                        }
                    }
                    else if (diff < bestTier2Diff)
                    {
                        bestTier2Diff = diff;
                        bestTier2 = candidate;
                    }
                }
                else
                {
                    var diff = w1 - w2;
                    if (isNatural)
                    {
                        if (diff < bestTier3Diff)
                        {
                            bestTier3Diff = diff;
                            bestTier3 = candidate;
                        }
                    }
                    else if (diff < bestTier4Diff)
                    {
                        bestTier4Diff = diff;
                        bestTier4 = candidate;
                    }
                }
            }

            // 优先级：自然断行且第二行更长 > 任意断行且第二行更长 > 自然断行 > 任意可容纳两行的断行 > 原文自然换行截断
            return bestTier1 ?? bestTier2 ?? bestTier3 ?? bestTier4 ?? normalized;
        }

        private static string NormalizeSingleLine(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;

            var sb = new StringBuilder(text.Length);
            var previousWasSpace = false;

            foreach (var ch in text.Trim())
            {
                if (ch is '\r' or '\n' or '\t' or ' ')
                {
                    if (!previousWasSpace)
                    {
                        sb.Append(' ');
                        previousWasSpace = true;
                    }
                }
                else
                {
                    sb.Append(ch);
                    previousWasSpace = false;
                }
            }

            return sb.ToString();
        }

        private static bool IsNaturalBreak(string text, int splitIndex, string line1, string line2)
        {
            var leftChar = line1[line1.Length - 1];
            var rightChar = line2[0];

            // 行尾不留孤立左括号/左引号，行首不出现右括号/逗号/句号等避头标点
            if (IsLineEndForbidden(leftChar) || IsLineStartForbidden(rightChar))
                return false;

            // 若切分点正好落在空白符处，不视为打断英文单词
            if (text[splitIndex - 1] == ' ' || text[splitIndex] == ' ')
                return true;

            // 避免把连续的英文单词、版本号（如 7.4）或数字（如 2026）从中间截断
            if (IsAsciiAlphaNum(leftChar) && IsAsciiAlphaNum(rightChar))
                return false;

            if (IsNumericConnector(leftChar) && IsAsciiAlphaNum(rightChar)
                && line1.Length >= 2 && IsAsciiAlphaNum(line1[line1.Length - 2]))
                return false;

            if (IsNumericConnector(rightChar) && IsAsciiAlphaNum(leftChar)
                && line2.Length >= 2 && IsAsciiAlphaNum(line2[1]))
                return false;

            return true;
        }

        private static bool IsAsciiAlphaNum(char c) =>
            (c >= '0' && c <= '9')
            || (c >= 'A' && c <= 'Z')
            || (c >= 'a' && c <= 'z');

        private static bool IsNumericConnector(char c) =>
            c is '.' or '-' or '/' or ':' or '_';

        private static bool IsLineStartForbidden(char c) => c is
            '，' or '。' or '、' or '；' or '：' or '！' or '？' or
            '》' or '」' or '』' or '】' or '）' or '〕' or '〉' or '”' or '’' or
            ',' or '.' or ';' or ':' or '!' or '?' or ')' or ']' or '}' or '%';

        private static bool IsLineEndForbidden(char c) => c is
            '《' or '「' or '『' or '【' or '（' or '〔' or '〈' or '“' or '‘' or
            '(' or '[' or '{';
    }
}
