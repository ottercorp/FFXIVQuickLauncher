#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using Serilog;
using XIVLauncher.Services;
using XIVLauncher.Settings;

namespace XIVLauncher.Avalonia.Services
{
    /// <summary>
    /// 基于 Avalonia FontManager 的系统字体枚举、存在性检查与全局动态字体应用服务。
    /// </summary>
    public sealed class AvaloniaFontService : IFontService
    {
        public const string AppFontFamilyResourceKey = "AppFontFamily";

        private string? _lastAppliedSignature;
        private Uri? _activeCollectionKey;
        private int _collectionGeneration;

        public IReadOnlyList<string> GetInstalledFontFamilies()
        {
            try
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var result = new List<string>();

                foreach (var family in FontManager.Current.SystemFonts)
                {
                    var name = LauncherFonts.NormalizeFontName(family.Name);
                    if (string.IsNullOrEmpty(name) || name.StartsWith('@'))
                        continue;

                    if (seen.Add(name))
                        result.Add(name);
                }

                result.Sort(StringComparer.CurrentCultureIgnoreCase);
                return result;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "读取系统已安装字体列表失败");
                return Array.Empty<string>();
            }
        }

        public bool IsFontAvailable(string? fontFamilyName)
        {
            var normalized = LauncherFonts.NormalizeFontName(fontFamilyName);
            if (normalized == null)
                return false;

            try
            {
                var systemFonts = FontManager.Current.SystemFonts;
                foreach (var family in systemFonts)
                {
                    if (string.Equals(family.Name, normalized, StringComparison.OrdinalIgnoreCase))
                        return true;

                    foreach (var alias in family.FamilyNames)
                    {
                        if (string.Equals(alias, normalized, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }

                // 兼容不同系统语言下的字体别名（如 Microsoft YaHei 与 微软雅黑）
                if (systemFonts.TryGetFamilyTypefaces(normalized, out var typefaces) && typefaces.Count > 0)
                    return true;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "校验字体 '{FontName}' 资源是否存在时发生异常", normalized);
            }

            return false;
        }

        public void ApplyFonts(string? customEnglishFont, string? customChineseFont)
        {
            var (validEnglish, validChinese) = LauncherFonts.ResolveAvailableFonts(
                customEnglishFont,
                customChineseFont,
                IsFontAvailable);

            var signature = $"{validEnglish ?? string.Empty}\u001F{validChinese ?? string.Empty}";

            void ApplyOnUiThread()
            {
                if (string.Equals(_lastAppliedSignature, signature, StringComparison.Ordinal))
                    return;

                var app = Application.Current;
                if (app == null)
                    return;

                var previousCollectionKey = _activeCollectionKey;

                try
                {
                    if (validEnglish == null && validChinese == null)
                    {
                        app.Resources[AppFontFamilyResourceKey] = FontFamily.Parse(LauncherFonts.DefaultFontFamily);
                        _activeCollectionKey = null;
                        _lastAppliedSignature = signature;
                        ScheduleRemoveOldCollection(previousCollectionKey);
                        Log.Information("已恢复启动器默认字体：{FontFamily}", LauncherFonts.DefaultFontFamily);
                        return;
                    }

                    // 每次切换递增集合 URI，确保 FontManager 内部字形/字体缓存不会命中旧配置
                    var generation = Interlocked.Increment(ref _collectionGeneration);
                    var nextCollectionKey = new Uri($"fonts:LauncherCustom{generation}", UriKind.Absolute);
                    var compositeCollection = new LauncherCompositeFontCollection(nextCollectionKey, validEnglish, validChinese);

                    FontManager.Current.AddFontCollection(compositeCollection);
                    app.Resources[AppFontFamilyResourceKey] = compositeCollection.CompositeFontFamily;
                    _activeCollectionKey = nextCollectionKey;
                    _lastAppliedSignature = signature;
                    ScheduleRemoveOldCollection(previousCollectionKey);

                    Log.Information(
                        "已应用启动器自定义字体集合 {CollectionKey}（英文={English}，中文={Chinese}）",
                        nextCollectionKey,
                        validEnglish ?? "<默认>",
                        validChinese ?? "<默认>");
                }
                catch (Exception ex)
                {
                    Log.Error(
                        ex,
                        "应用自定义字体失败（英文={English}，中文={Chinese}），已回退至默认字体",
                        validEnglish ?? "<默认>",
                        validChinese ?? "<默认>");
                    app.Resources[AppFontFamilyResourceKey] = FontFamily.Parse(LauncherFonts.DefaultFontFamily);
                    _activeCollectionKey = null;
                    _lastAppliedSignature = "\u001F";
                    ScheduleRemoveOldCollection(previousCollectionKey);
                }
            }

            if (Dispatcher.UIThread.CheckAccess())
            {
                ApplyOnUiThread();
            }
            else
            {
                Dispatcher.UIThread.Post(ApplyOnUiThread);
            }
        }

        private static void ScheduleRemoveOldCollection(Uri? oldCollectionKey)
        {
            if (oldCollectionKey == null)
                return;

            // 延迟到当前渲染帧完成后再移除旧字体集合，避免正在绘制中的文本引用失效
            Dispatcher.UIThread.Post(() =>
            {
                try
                {
                    FontManager.Current.RemoveFontCollection(oldCollectionKey);
                }
                catch (Exception ex)
                {
                    Log.Debug(ex, "移除旧自定义字体集合 {CollectionKey} 时出错", oldCollectionKey);
                }
            }, DispatcherPriority.Background);
        }
    }
}
