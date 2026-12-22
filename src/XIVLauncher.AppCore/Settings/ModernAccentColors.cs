#nullable enable

using System;
using System.Collections.Generic;

namespace XIVLauncher.Settings
{
    /// <summary>
    /// 现代界面品牌强调色的规范化与持久化格式（#RRGGBB）。
    /// </summary>
    public static class ModernAccentColors
    {
        public const string Default = "#7748F5";

        private static readonly Dictionary<string, string> LegacyPresetAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["#7C4BFF"] = "#7748F5",
            ["#3B82F6"] = "#397DEC",
            ["#06B6D4"] = "#0FA4BE",
            ["#10B981"] = "#17A576",
            ["#65A30D"] = "#5C9013",
            ["#F59E0B"] = "#DE9315",
            ["#EF4444"] = "#E54141",
            ["#EC4899"] = "#E24593",
        };

        public static string Normalize(string? value) =>
            TryNormalize(value, out var normalized)
                ? LegacyPresetAliases.GetValueOrDefault(normalized, normalized)
                : Default;

        public static bool TryNormalize(string? value, out string normalized)
        {
            normalized = Default;
            if (string.IsNullOrWhiteSpace(value))
                return false;

            var trimmed = value.Trim();
            var hex = trimmed.StartsWith("#", StringComparison.Ordinal) ? trimmed[1..] : trimmed;

            if (hex.Length != 6)
                return false;

            foreach (var c in hex)
            {
                if (!Uri.IsHexDigit(c))
                    return false;
            }

            normalized = "#" + hex.ToUpperInvariant();
            return true;
        }
    }
}
