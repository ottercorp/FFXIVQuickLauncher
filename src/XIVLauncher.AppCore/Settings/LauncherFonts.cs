#nullable enable

using System;
using System.Collections.Generic;
using Serilog;

namespace XIVLauncher.Settings
{
    /// <summary>
    /// 启动器自定义字体配置与回退链解析工具。
    /// </summary>
    public static class LauncherFonts
    {
        /// <summary>
        /// 未设置自定义字体或字体不可用时使用的原始默认字体链。
        /// </summary>
        public const string DefaultFontFamily = "Microsoft YaHei UI, Segoe UI, fonts:Inter#Inter";

        /// <summary>
        /// 默认英文字体回退链（不含中文字符，便于在仅自定义中文字体时保持默认英文显示）。
        /// </summary>
        public const string DefaultEnglishFallback = "Segoe UI, fonts:Inter#Inter";

        /// <summary>
        /// 默认中文字体回退项。
        /// </summary>
        public const string DefaultChineseFallback = "Microsoft YaHei UI";

        /// <summary>
        /// 规范化字体名称；空字符串或包含字体链分隔符的非法值返回 null（视为未设置）。
        /// </summary>
        public static string? NormalizeFontName(string? fontName)
        {
            if (string.IsNullOrWhiteSpace(fontName))
                return null;

            var trimmed = fontName.Trim();
            if (trimmed.Contains(',') || trimmed.Contains('#'))
                return null;

            return trimmed;
        }

        /// <summary>
        /// 校验并解析用户配置的英文字体与中文字体；未设置或系统中未找到资源时对应项返回 null。
        /// </summary>
        public static (string? EnglishFont, string? ChineseFont) ResolveAvailableFonts(
            string? customEnglishFont,
            string? customChineseFont,
            Func<string, bool> isFontAvailable)
        {
            if (isFontAvailable == null)
                throw new ArgumentNullException(nameof(isFontAvailable));

            var normalizedEnglish = NormalizeFontName(customEnglishFont);
            var normalizedChinese = NormalizeFontName(customChineseFont);

            string? validEnglish = null;
            if (normalizedEnglish != null)
            {
                if (isFontAvailable(normalizedEnglish))
                {
                    validEnglish = normalizedEnglish;
                }
                else
                {
                    Log.Warning("自定义英文字体 '{FontName}' 未找到系统字体资源，已回退至默认字体", normalizedEnglish);
                }
            }

            string? validChinese = null;
            if (normalizedChinese != null)
            {
                if (isFontAvailable(normalizedChinese))
                {
                    validChinese = normalizedChinese;
                }
                else
                {
                    Log.Warning("自定义中文字体 '{FontName}' 未找到系统字体资源，已回退至默认字体", normalizedChinese);
                }
            }

            return (validEnglish, validChinese);
        }

        /// <summary>
        /// 按用户配置的英文字体与中文字体构建可读的 FontFamily 描述链；
        /// 若某项未设置或在当前系统中未找到对应字体资源，则自动回退到原有默认字体。
        /// </summary>
        public static string BuildFontFamilyString(
            string? customEnglishFont,
            string? customChineseFont,
            Func<string, bool> isFontAvailable)
        {
            var (validEnglish, validChinese) = ResolveAvailableFonts(
                customEnglishFont,
                customChineseFont,
                isFontAvailable);

            if (validEnglish == null && validChinese == null)
                return DefaultFontFamily;

            // 仅设置了自定义中文字体时：把不含中文的默认英文字体排在前面，确保英文仍沿用默认字体、中文使用自定义中文字体。
            if (validEnglish == null)
                return JoinDistinct(DefaultEnglishFallback, validChinese!, DefaultChineseFallback);

            // 仅设置了自定义英文字体时：自定义英文字体优先，缺失的中文字符回退到默认字体链。
            if (validChinese == null)
                return JoinDistinct(validEnglish, DefaultChineseFallback, DefaultEnglishFallback);

            // 同时设置了英文字体与中文字体：英文字体优先匹配拉丁字符，中文字符自动回退至自定义中文字体，最后以默认字体链兜底。
            return JoinDistinct(validEnglish, validChinese, DefaultChineseFallback, DefaultEnglishFallback);
        }

        private static string JoinDistinct(params string[] segments)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ordered = new List<string>(8);

            foreach (var segment in segments)
            {
                if (string.IsNullOrWhiteSpace(segment))
                    continue;

                foreach (var rawPart in segment.Split(','))
                {
                    var part = rawPart.Trim();
                    if (part.Length == 0 || !seen.Add(part))
                        continue;

                    ordered.Add(part);
                }
            }

            return ordered.Count > 0 ? string.Join(", ", ordered) : DefaultFontFamily;
        }
    }

    /// <summary>
    /// 设置页字体下拉框选项模型。
    /// </summary>
    public sealed class FontOption
    {
        public const string DefaultDisplayName = "默认";

        public FontOption(string? value, string displayName, bool isMissing = false)
        {
            Value = LauncherFonts.NormalizeFontName(value);
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? DefaultDisplayName : displayName;
            IsMissing = isMissing;
        }

        /// <summary>
        /// 写入配置的字体族名称；为 null 时表示使用启动器默认字体。
        /// </summary>
        public string? Value { get; }

        /// <summary>
        /// 下拉框中展示的名称。
        /// </summary>
        public string DisplayName { get; }

        /// <summary>
        /// 是否为配置中存在但当前系统未找到资源的字体。
        /// </summary>
        public bool IsMissing { get; }

        /// <summary>
        /// 是否为默认字体选项。
        /// </summary>
        public bool IsDefault => Value == null;

        /// <summary>
        /// 按关键字判断当前选项是否匹配筛选条件（忽略大小写）。
        /// </summary>
        public bool MatchesKeyword(string? keyword)
        {
            if (string.IsNullOrWhiteSpace(keyword))
                return true;

            var trimmed = keyword.Trim();
            if (DisplayName.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
                return true;

            if (Value != null && Value.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
                return true;

            if (IsDefault && ("default".Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                || "默认".Contains(trimmed, StringComparison.OrdinalIgnoreCase)))
                return true;

            return false;
        }

        public override string ToString() => DisplayName;
    }
}
