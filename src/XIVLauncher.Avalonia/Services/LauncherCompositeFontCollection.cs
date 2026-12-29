#nullable enable

using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using XIVLauncher.Settings;

namespace XIVLauncher.Avalonia.Services
{
    /// <summary>
    /// 启动器自定义中英文字体复合集合：
    /// Avalonia 默认逗号拼接的 FontFamily 在主字体存在但缺少汉字字形时会直接落入系统默认中文字体，
    /// 不会继续尝试列表中的自定义中文字体。通过注册自定义 IFontCollection，可在主字体缺失字符时
    /// 由 TryMatchCharacter 显式优先匹配用户选定的中文字体，再回退到原有默认字体与系统兜底。
    /// </summary>
    internal sealed class LauncherCompositeFontCollection : IFontCollection
    {
        public const string VirtualFamilyName = "LauncherUI";

        private readonly FontFamily[] _families;
        private readonly string[] _primaryCandidates;
        private readonly string[] _fallbackCandidates;
        private readonly ConcurrentDictionary<(string Candidate, FontStyle Style, FontWeight Weight, FontStretch Stretch), GlyphTypeface?> _typefaceCache = new();
        private readonly ConcurrentDictionary<string, FontFamily> _fontFamilyCache = new(StringComparer.OrdinalIgnoreCase);

        public Uri Key { get; }

        public FontFamily CompositeFontFamily => _families[0];

        public int Count => _families.Length;

        public FontFamily this[int index] => _families[index];

        public LauncherCompositeFontCollection(Uri key, string? englishFont, string? chineseFont)
        {
            Key = key ?? throw new ArgumentNullException(nameof(key));
            _families = [new FontFamily($"{key.OriginalString}#{VirtualFamilyName}")];

            // 主字体顺序（负责英文/数字等基础字形）：自定义英文字体 -> 默认英文字体（Segoe UI / Inter）-> 默认中文字体
            _primaryCandidates = BuildDistinctList(
                englishFont,
                LauncherFonts.DefaultEnglishFallback,
                LauncherFonts.DefaultChineseFallback);

            // 缺字回退顺序（负责主字体缺失的中文/CJK 字符）：自定义中文字体 -> 默认中文字体 -> 自定义英文字体 -> 默认英文字体
            _fallbackCandidates = BuildDistinctList(
                chineseFont,
                LauncherFonts.DefaultChineseFallback,
                englishFont,
                LauncherFonts.DefaultEnglishFallback);
        }

        public bool TryGetGlyphTypeface(
            string familyName,
            FontStyle style,
            FontWeight weight,
            FontStretch stretch,
            [NotNullWhen(true)] out GlyphTypeface? glyphTypeface)
        {
            foreach (var candidate in _primaryCandidates)
            {
                if (TryResolveGlyphTypeface(candidate, style, weight, stretch, out glyphTypeface))
                    return true;
            }

            glyphTypeface = null;
            return false;
        }

        public bool TryGetNearestMatch(
            string familyName,
            FontStyle style,
            FontWeight weight,
            FontStretch stretch,
            [NotNullWhen(true)] out GlyphTypeface? glyphTypeface)
        {
            return TryGetGlyphTypeface(familyName, style, weight, stretch, out glyphTypeface);
        }

        public bool TryMatchCharacter(
            int codepoint,
            FontStyle style,
            FontWeight weight,
            FontStretch stretch,
            string? familyName,
            CultureInfo? culture,
            out Typeface typeface)
        {
            foreach (var candidate in _fallbackCandidates)
            {
                if (TryResolveGlyphTypeface(candidate, style, weight, stretch, out var glyphTypeface)
                    && glyphTypeface.CharacterToGlyphMap.TryGetGlyph(codepoint, out var glyph)
                    && glyph != 0)
                {
                    var matchedFamily = _fontFamilyCache.GetOrAdd(candidate, static name => FontFamily.Parse(name));
                    typeface = new Typeface(matchedFamily, style, weight, stretch);
                    return true;
                }
            }

            typeface = default;
            return false;
        }

        public bool TryGetFamilyTypefaces(
            string familyName,
            [NotNullWhen(true)] out IReadOnlyList<Typeface>? familyTypefaces)
        {
            foreach (var candidate in _primaryCandidates)
            {
                if (!candidate.Contains('#')
                    && FontManager.Current.SystemFonts.TryGetFamilyTypefaces(candidate, out familyTypefaces)
                    && familyTypefaces.Count > 0)
                {
                    return true;
                }
            }

            familyTypefaces = null;
            return false;
        }

        public bool TryCreateSyntheticGlyphTypeface(
            GlyphTypeface glyphTypeface,
            FontStyle style,
            FontWeight weight,
            FontStretch stretch,
            [NotNullWhen(true)] out GlyphTypeface? syntheticGlyphTypeface)
        {
            return FontManager.Current.SystemFonts.TryCreateSyntheticGlyphTypeface(
                glyphTypeface,
                style,
                weight,
                stretch,
                out syntheticGlyphTypeface);
        }

        private bool TryResolveGlyphTypeface(
            string candidate,
            FontStyle style,
            FontWeight weight,
            FontStretch stretch,
            [NotNullWhen(true)] out GlyphTypeface? glyphTypeface)
        {
            var resolved = _typefaceCache.GetOrAdd((candidate, style, weight, stretch), static key =>
            {
                if (key.Candidate.Contains('#'))
                {
                    var embeddedFamily = FontFamily.Parse(key.Candidate);
                    return FontManager.Current.TryGetGlyphTypeface(
                        new Typeface(embeddedFamily, key.Style, key.Weight, key.Stretch),
                        out var embeddedGlyph)
                        ? embeddedGlyph
                        : null;
                }

                var systemFonts = FontManager.Current.SystemFonts;
                if (systemFonts.TryGetGlyphTypeface(key.Candidate, key.Style, key.Weight, key.Stretch, out var exactGlyph))
                    return exactGlyph;

                if (systemFonts.TryGetNearestMatch(key.Candidate, key.Style, key.Weight, key.Stretch, out var nearestGlyph))
                    return nearestGlyph;

                return null;
            });

            glyphTypeface = resolved;
            return resolved != null;
        }

        private static string[] BuildDistinctList(params string?[] segments)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<string>(6);

            foreach (var segment in segments)
            {
                if (string.IsNullOrWhiteSpace(segment))
                    continue;

                foreach (var rawPart in segment.Split(','))
                {
                    var part = rawPart.Trim();
                    if (part.Length == 0 || !seen.Add(part))
                        continue;

                    list.Add(part);
                }
            }

            return list.ToArray();
        }

        public IEnumerator<FontFamily> GetEnumerator() => ((IEnumerable<FontFamily>)_families).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => _families.GetEnumerator();

        public void Dispose()
        {
            // 仅清理引用缓存，不释放从 SystemFonts 借用的共享 GlyphTypeface 实例
            _typefaceCache.Clear();
            _fontFamilyCache.Clear();
        }
    }
}
