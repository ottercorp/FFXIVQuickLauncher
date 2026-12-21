#nullable enable

using System;

namespace XIVLauncher.Settings
{
    /// <summary>
    /// 现代界面品牌强调色的规范化与持久化格式（#RRGGBB）。
    /// </summary>
    public static class ModernAccentColors
    {
        public const string Default = "#7C4BFF";

        public static string Normalize(string? value) =>
            TryNormalize(value, out var normalized) ? normalized : Default;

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
