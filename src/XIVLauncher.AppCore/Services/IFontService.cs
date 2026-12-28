#nullable enable

using System;
using System.Collections.Generic;

namespace XIVLauncher.Services
{
    /// <summary>
    /// 系统字体枚举、可用性校验与全局界面字体应用服务。
    /// </summary>
    public interface IFontService
    {
        /// <summary>
        /// 获取当前系统已安装的字体族名称列表（已去重排序）。
        /// </summary>
        IReadOnlyList<string> GetInstalledFontFamilies();

        /// <summary>
        /// 判断指定字体名称在当前系统中是否存在可用字体资源。
        /// </summary>
        bool IsFontAvailable(string? fontFamilyName);

        /// <summary>
        /// 将自定义英文字体与中文字体应用到全局界面；未设置或找不到资源时回退至默认字体。
        /// </summary>
        void ApplyFonts(string? customEnglishFont, string? customChineseFont);
    }

    internal sealed class DefaultFontService : IFontService
    {
        public IReadOnlyList<string> GetInstalledFontFamilies() => Array.Empty<string>();

        public bool IsFontAvailable(string? fontFamilyName) => false;

        public void ApplyFonts(string? customEnglishFont, string? customChineseFont)
        {
        }
    }
}
