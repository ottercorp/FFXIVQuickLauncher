#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia.Media;

namespace XIVLauncher.Avalonia.Views.Modern
{
    /// <summary>
    /// 官网新闻富文本色彩明暗主题自适应器：
    /// 官网文章在深色网页背景下常硬编码 #DAA520 / #FFA07A / #FF8C00 / #FF0000 / #6b993d 等文字色，
    /// 本工具在保留原有色相的前提下按当前深浅主题背景校准对比度（WCAG AA 4.5:1），避免浅色刺眼或暗色发灰不可读。
    /// </summary>
    internal static class NewsColorContrastHelper
    {
        private static readonly Color DarkSurface = Color.Parse("#FF18181F");
        private static readonly Color LightSurface = Color.Parse("#FFF4F5F8");

        private static readonly Regex RgbRegex = new(
            @"^rgba?\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})(?:\s*,\s*[\d.]+)?\s*\)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Dictionary<string, Color> NamedColors = new(StringComparer.OrdinalIgnoreCase)
        {
            ["red"] = Color.Parse("#FFFF0000"),
            ["orange"] = Color.Parse("#FFFFA500"),
            ["darkorange"] = Color.Parse("#FFFF8C00"),
            ["gold"] = Color.Parse("#FFFFD700"),
            ["goldenrod"] = Color.Parse("#FFDAA520"),
            ["yellow"] = Color.Parse("#FFFFFF00"),
            ["green"] = Color.Parse("#FF008000"),
            ["forestgreen"] = Color.Parse("#FF228B22"),
            ["limegreen"] = Color.Parse("#FF32CD32"),
            ["teal"] = Color.Parse("#FF008080"),
            ["cyan"] = Color.Parse("#FF00FFFF"),
            ["blue"] = Color.Parse("#FF0000FF"),
            ["dodgerblue"] = Color.Parse("#FF1E90FF"),
            ["royalblue"] = Color.Parse("#FF4169E1"),
            ["purple"] = Color.Parse("#FF800080"),
            ["magenta"] = Color.Parse("#FFFF00FF"),
            ["pink"] = Color.Parse("#FFFFC0CB"),
            ["salmon"] = Color.Parse("#FFFA8072"),
            ["lightsalmon"] = Color.Parse("#FFFFA07A"),
            ["crimson"] = Color.Parse("#FFDC143C"),
            ["white"] = Color.Parse("#FFFFFFFF"),
            ["black"] = Color.Parse("#FF000000"),
            ["gray"] = Color.Parse("#FF808080"),
            ["grey"] = Color.Parse("#FF808080"),
        };

        /// <summary>
        /// 解析 HTML 颜色值并按深浅主题返回保证可读性的纯色画刷；无法解析或近乎中性黑白时返回 null 以回退主题正文色。
        /// </summary>
        public static SolidColorBrush? TryCreateAdaptedBrush(string? rawColor, bool isDarkTheme)
        {
            if (!TryParseHtmlColor(rawColor, out var parsed))
                return null;

            RgbToHsl(parsed, out var h, out var s, out var l);

            // 极低饱和度的黑白灰（通常是编辑器残留默认色）直接交回主题正文色，避免深浅模式出现黑字配黑底或白字配白底
            if (s < 0.08)
            {
                if ((isDarkTheme && l < 0.45) || (!isDarkTheme && l > 0.55))
                    return null;
            }

            // 刺眼纯红在深浅模式下适度柔化，保持语义醒目但不刺眼
            if (parsed.R >= 235 && parsed.G <= 35 && parsed.B <= 35)
            {
                return new SolidColorBrush(isDarkTheme ? Color.Parse("#FFFF7076") : Color.Parse("#FFD42C36"));
            }

            var surface = isDarkTheme ? DarkSurface : LightSurface;
            var candidate = parsed;
            if (ComputeContrastRatio(candidate, surface) >= 4.5)
                return new SolidColorBrush(candidate);

            // 保持色相不变，沿亮度轴二分/步进逼近 4.6 对比度（深色模式提亮、浅色模式压深）
            var adjustedL = l;
            var adjustedS = Math.Min(s, isDarkTheme ? 0.88 : 0.85);
            for (var step = 0; step < 18; step++)
            {
                adjustedL = isDarkTheme
                    ? Math.Min(0.92, adjustedL + 0.035)
                    : Math.Max(0.16, adjustedL - 0.035);

                candidate = HslToRgb(h, adjustedS, adjustedL);
                if (ComputeContrastRatio(candidate, surface) >= 4.6)
                    break;
            }

            return new SolidColorBrush(candidate);
        }

        public static bool TryParseHtmlColor(string? raw, out Color color)
        {
            color = default;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            var trimmed = raw.Trim();
            if (NamedColors.TryGetValue(trimmed, out color))
                return true;

            if (trimmed.StartsWith('#'))
            {
                var hex = trimmed[1..];
                if (hex.Length == 3)
                {
                    hex = string.Concat(hex[0], hex[0], hex[1], hex[1], hex[2], hex[2]);
                }

                if (hex.Length == 6 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
                {
                    color = Color.FromRgb((byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF));
                    return true;
                }

                if (hex.Length == 8 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var argb))
                {
                    color = Color.FromArgb(
                        (byte)((argb >> 24) & 0xFF),
                        (byte)((argb >> 16) & 0xFF),
                        (byte)((argb >> 8) & 0xFF),
                        (byte)(argb & 0xFF));
                    return true;
                }

                return false;
            }

            var rgbMatch = RgbRegex.Match(trimmed);
            if (rgbMatch.Success)
            {
                if (byte.TryParse(rgbMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var r)
                    && byte.TryParse(rgbMatch.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var g)
                    && byte.TryParse(rgbMatch.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var b))
                {
                    color = Color.FromRgb(r, g, b);
                    return true;
                }
            }

            return false;
        }

        private static double ComputeContrastRatio(Color a, Color b)
        {
            var la = RelativeLuminance(a);
            var lb = RelativeLuminance(b);
            var lighter = Math.Max(la, lb);
            var darker = Math.Min(la, lb);
            return (lighter + 0.05) / (darker + 0.05);
        }

        private static double RelativeLuminance(Color c)
        {
            static double Channel(byte v)
            {
                var s = v / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
        }

        private static void RgbToHsl(Color c, out double h, out double s, out double l)
        {
            var r = c.R / 255.0;
            var g = c.G / 255.0;
            var b = c.B / 255.0;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            var delta = max - min;

            l = (max + min) * 0.5;
            if (delta < 1e-6)
            {
                h = 0;
                s = 0;
                return;
            }

            s = l > 0.5 ? delta / (2.0 - max - min) : delta / (max + min);

            if (Math.Abs(max - r) < 1e-6)
                h = (g - b) / delta + (g < b ? 6.0 : 0.0);
            else if (Math.Abs(max - g) < 1e-6)
                h = (b - r) / delta + 2.0;
            else
                h = (r - g) / delta + 4.0;

            h /= 6.0;
        }

        private static Color HslToRgb(double h, double s, double l)
        {
            static double HueToRgb(double p, double q, double t)
            {
                if (t < 0) t += 1;
                if (t > 1) t -= 1;
                if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
                if (t < 0.5) return q;
                if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6.0;
                return p;
            }

            double r, g, b;
            if (s < 1e-6)
            {
                r = g = b = l;
            }
            else
            {
                var q = l < 0.5 ? l * (1.0 + s) : l + s - l * s;
                var p = 2.0 * l - q;
                r = HueToRgb(p, q, h + 1.0 / 3.0);
                g = HueToRgb(p, q, h);
                b = HueToRgb(p, q, h - 1.0 / 3.0);
            }

            return Color.FromRgb(
                (byte)Math.Clamp(Math.Round(r * 255.0), 0, 255),
                (byte)Math.Clamp(Math.Round(g * 255.0), 0, 255),
                (byte)Math.Clamp(Math.Round(b * 255.0), 0, 255));
        }
    }
}
