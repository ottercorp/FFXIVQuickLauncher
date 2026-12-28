#nullable enable

using System;
using System.Collections.Generic;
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

        private string? _lastAppliedFontFamily;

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
            var resolvedFamilyString = LauncherFonts.BuildFontFamilyString(
                customEnglishFont,
                customChineseFont,
                IsFontAvailable);

            void ApplyOnUiThread()
            {
                if (string.Equals(_lastAppliedFontFamily, resolvedFamilyString, StringComparison.Ordinal))
                    return;

                var app = Application.Current;
                if (app == null)
                    return;

                try
                {
                    app.Resources[AppFontFamilyResourceKey] = FontFamily.Parse(resolvedFamilyString);
                    _lastAppliedFontFamily = resolvedFamilyString;
                    Log.Information(
                        "已应用启动器字体：{FontFamily}（英文={English}，中文={Chinese}）",
                        resolvedFamilyString,
                        customEnglishFont ?? "<默认>",
                        customChineseFont ?? "<默认>");
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "解析或应用自定义字体 '{FontFamily}' 失败，已回退至默认字体", resolvedFamilyString);
                    app.Resources[AppFontFamilyResourceKey] = FontFamily.Parse(LauncherFonts.DefaultFontFamily);
                    _lastAppliedFontFamily = LauncherFonts.DefaultFontFamily;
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
    }
}
