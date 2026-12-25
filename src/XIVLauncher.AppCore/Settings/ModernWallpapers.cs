#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace XIVLauncher.Settings
{
    /// <summary>
    /// 现代界面背景壁纸的标识规范、数量限制、旧版迁移与多选随机解析工具。
    /// </summary>
    public static class ModernWallpapers
    {
        public const int DefaultBuiltInIndex = 11;
        public const int MinBuiltInIndex = 1;
        public const int MaxBuiltInIndex = 12;
        public const int MaxCustomWallpapers = 4;

        private const string BuiltInKeyPrefix = "builtin:";
        private const string CustomKeyPrefix = "custom:";

        public static StringComparer PathComparer =>
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        public static StringComparer KeyComparer => PathComparer;

        public static int NormalizeBuiltInIndex(int? index)
        {
            var value = index.GetValueOrDefault(DefaultBuiltInIndex);
            return value is >= MinBuiltInIndex and <= MaxBuiltInIndex ? value : DefaultBuiltInIndex;
        }

        public static string NormalizePath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return string.Empty;

            var trimmed = path.Trim();
            try
            {
                return Path.GetFullPath(trimmed);
            }
            catch
            {
                return trimmed;
            }
        }

        public static string BuildBuiltInKey(int index) =>
            $"{BuiltInKeyPrefix}{NormalizeBuiltInIndex(index).ToString(CultureInfo.InvariantCulture)}";

        public static string BuildCustomKey(string filePath) =>
            $"{CustomKeyPrefix}{NormalizePath(filePath)}";

        public static bool TryParseBuiltInKey(string? key, out int index)
        {
            index = DefaultBuiltInIndex;
            if (string.IsNullOrWhiteSpace(key))
                return false;

            var trimmed = key.Trim();
            if (!trimmed.StartsWith(BuiltInKeyPrefix, StringComparison.OrdinalIgnoreCase))
                return false;

            var rawIndex = trimmed[BuiltInKeyPrefix.Length..];
            if (!int.TryParse(rawIndex, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                return false;

            if (parsed is < MinBuiltInIndex or > MaxBuiltInIndex)
                return false;

            index = parsed;
            return true;
        }

        public static bool TryParseCustomKey(string? key, out string filePath)
        {
            filePath = string.Empty;
            if (string.IsNullOrWhiteSpace(key))
                return false;

            var trimmed = key.Trim();
            if (!trimmed.StartsWith(CustomKeyPrefix, StringComparison.OrdinalIgnoreCase))
                return false;

            var normalized = NormalizePath(trimmed[CustomKeyPrefix.Length..]);
            if (string.IsNullOrEmpty(normalized))
                return false;

            filePath = normalized;
            return true;
        }

        /// <summary>
        /// 从设置中解析有效的自定义壁纸列表（兼容旧版单路径字段，按需校验文件存在，最多保留 4 张）。
        /// </summary>
        public static List<string> ResolveCustomWallpapers(ILauncherSettingsV3 settings, bool requireExistingFiles = true)
        {
            ArgumentNullException.ThrowIfNull(settings);

            IEnumerable<string>? rawPaths = settings.ModernCustomWallpaperPaths;

            // 仅当新字段均未初始化时，兼容迁移旧版单张自定义壁纸配置
            if (rawPaths == null
                && settings.ModernSelectedWallpapers == null
                && !string.IsNullOrWhiteSpace(settings.ModernCustomWallpaperPath))
            {
                rawPaths = [settings.ModernCustomWallpaperPath];
            }

            var result = new List<string>(MaxCustomWallpapers);
            if (rawPaths == null)
                return result;

            var seen = new HashSet<string>(PathComparer);
            foreach (var raw in rawPaths)
            {
                if (result.Count >= MaxCustomWallpapers)
                    break;

                var normalized = NormalizePath(raw);
                if (string.IsNullOrEmpty(normalized) || !seen.Add(normalized))
                    continue;

                if (requireExistingFiles && !IsUsableFile(normalized))
                    continue;

                result.Add(normalized);
            }

            return result;
        }

        /// <summary>
        /// 从设置中解析有效的已选壁纸列表（兼容旧版单选字段，并确保至少保留 1 项有效壁纸）。
        /// </summary>
        public static List<string> ResolveSelectedWallpapers(
            ILauncherSettingsV3 settings,
            IReadOnlyList<string> validCustomPaths)
        {
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(validCustomPaths);

            var customPathLookup = new Dictionary<string, string>(PathComparer);
            foreach (var path in validCustomPaths)
            {
                var normalized = NormalizePath(path);
                if (!string.IsNullOrEmpty(normalized))
                    customPathLookup.TryAdd(normalized, normalized);
            }

            var result = new List<string>();
            var seen = new HashSet<string>(KeyComparer);

            if (settings.ModernSelectedWallpapers != null)
            {
                foreach (var rawKey in settings.ModernSelectedWallpapers)
                {
                    if (TryParseBuiltInKey(rawKey, out var builtInIndex))
                    {
                        var key = BuildBuiltInKey(builtInIndex);
                        if (seen.Add(key))
                            result.Add(key);
                    }
                    else if (TryParseCustomKey(rawKey, out var customPath)
                        && customPathLookup.TryGetValue(customPath, out var canonicalPath))
                    {
                        var key = BuildCustomKey(canonicalPath);
                        if (seen.Add(key))
                            result.Add(key);
                    }
                }
            }
            else
            {
                // 旧版配置迁移：若配置了单张有效自定义壁纸则选中它，否则选中旧版内置编号
                var legacyCustomPath = NormalizePath(settings.ModernCustomWallpaperPath);
                if (!string.IsNullOrEmpty(legacyCustomPath)
                    && customPathLookup.TryGetValue(legacyCustomPath, out var canonicalLegacy))
                {
                    result.Add(BuildCustomKey(canonicalLegacy));
                }
                else
                {
                    result.Add(BuildBuiltInKey(NormalizeBuiltInIndex(settings.ModernWallpaperIndex)));
                }
            }

            if (result.Count == 0)
                result.Add(BuildBuiltInKey(NormalizeBuiltInIndex(settings.ModernWallpaperIndex)));

            return result;
        }

        /// <summary>
        /// 从已选壁纸列表中随机挑选一张；仅选中一张时直接返回该壁纸。
        /// </summary>
        public static string PickRandomOrSingle(IReadOnlyList<string> selectedKeys, Random? random = null)
        {
            if (selectedKeys == null || selectedKeys.Count == 0)
                return BuildBuiltInKey(DefaultBuiltInIndex);

            if (selectedKeys.Count == 1)
                return selectedKeys[0];

            var rng = random ?? Random.Shared;
            return selectedKeys[rng.Next(selectedKeys.Count)];
        }

        /// <summary>
        /// 将壁纸键解包为渲染所需的内置编号与自定义文件路径。
        /// </summary>
        public static (int BuiltInIndex, string? CustomPath) ExtractWallpaperTarget(
            string? wallpaperKey,
            int fallbackBuiltInIndex = DefaultBuiltInIndex)
        {
            var fallback = NormalizeBuiltInIndex(fallbackBuiltInIndex);
            if (TryParseCustomKey(wallpaperKey, out var customPath))
                return (fallback, customPath);

            if (TryParseBuiltInKey(wallpaperKey, out var builtInIndex))
                return (builtInIndex, null);

            return (fallback, null);
        }

        private static bool IsUsableFile(string path)
        {
            try
            {
                var info = new FileInfo(path);
                return info.Exists && info.Length > 0;
            }
            catch
            {
                return false;
            }
        }
    }
}
