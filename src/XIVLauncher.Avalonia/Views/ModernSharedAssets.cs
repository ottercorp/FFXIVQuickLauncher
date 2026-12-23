#nullable enable

using System;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Serilog;

namespace XIVLauncher.Avalonia.Views
{
    /// <summary>
    /// 现代模式全局共享静态位图单例池：
    /// 避免在 XAML 多处或 DataTemplate 每行使用 avares:// 字符串触发 Avalonia 重复解码同一张静态图片，
    /// 并对超大静态资源按实际显示需求降采样（如 1000x999 的 logo 降至 312px），大幅降低启动耗时与原生内存占用。
    /// </summary>
    public static class ModernSharedAssets
    {
        private static readonly Lazy<Bitmap?> FfxivLogoLazy = new(() =>
            LoadAsset("avares://XIVLauncherCN/Resources/Modern/ffxiv_logo.png", decodeWidth: 512));

        private static readonly Lazy<Bitmap?> PlaceholderNewsLazy = new(() =>
            LoadAsset("avares://XIVLauncherCN/Resources/placeholder-news.png", decodeWidth: 480));

        private static readonly Lazy<Bitmap?> AppLogoLazy = new(() =>
            LoadAsset("avares://XIVLauncherCN/Resources/logo.png", decodeWidth: 312));

        /// <summary>
        /// 现代模式左下角与登录侧栏共用的官方 FFXIV Logo。
        /// </summary>
        public static Bitmap? FfxivLogo => FfxivLogoLazy.Value;

        /// <summary>
        /// 横幅与公告列表共用的默认占位图。
        /// </summary>
        public static Bitmap? PlaceholderNews => PlaceholderNewsLazy.Value;

        /// <summary>
        /// 设置“关于”页使用的应用 Logo（按 2x 显示尺寸降采样）。
        /// </summary>
        public static Bitmap? AppLogo => AppLogoLazy.Value;

        private static Bitmap? LoadAsset(string uriText, int? decodeWidth)
        {
            try
            {
                using var stream = AssetLoader.Open(new Uri(uriText));
                return decodeWidth.HasValue
                    ? Bitmap.DecodeToWidth(stream, decodeWidth.Value, BitmapInterpolationMode.MediumQuality)
                    : new Bitmap(stream);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "加载现代模式共享静态图像失败: {AssetUri}", uriText);
                return null;
            }
        }
    }
}
