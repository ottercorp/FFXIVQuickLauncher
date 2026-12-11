#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Serilog;

namespace XIVLauncher.Avalonia.Views
{
    /// <summary>
    /// 现代主题单格壁纸项（对应原版底部 12 格资料片壁纸切换器，同时支持深色与浅色两套图）。
    /// </summary>
    public sealed class ModernWallpaperItem : INotifyPropertyChanged
    {
        private static readonly ConcurrentDictionary<string, Bitmap?> BitmapCache = new();
        private static readonly ConcurrentDictionary<string, Bitmap?> ThumbnailCache = new();

        private bool _isSelected;
        private bool _isDarkTheme = true;

        public ModernWallpaperItem(int index, string displayName)
        {
            Index = index;
            DisplayName = displayName;
        }

        public int Index { get; }

        public string DisplayName { get; }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value)
                    return;

                _isSelected = value;
                OnPropertyChanged();
            }
        }

        public bool IsDarkTheme
        {
            get => _isDarkTheme;
            set
            {
                if (_isDarkTheme == value)
                    return;

                _isDarkTheme = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ThumbnailBitmap));
                OnPropertyChanged(nameof(PreviewBitmap));
            }
        }

        /// <summary>
        /// 底部圆形切换按钮使用的轻量缩略图（解码宽度 96px 以降低内存占用）。
        /// </summary>
        public Bitmap? ThumbnailBitmap => LoadThumbnail(Index, IsDarkTheme, decodeWidth: 96);

        /// <summary>
        /// 鼠标悬停时弹出的预览图（解码宽度 320px）。
        /// </summary>
        public Bitmap? PreviewBitmap => LoadThumbnail(Index, IsDarkTheme, decodeWidth: 320);

        /// <summary>
        /// 获取指定编号与主题模式下的高清主背景图。
        /// </summary>
        public static Bitmap? LoadFullWallpaper(int index, bool isDarkTheme)
        {
            var uriText = BuildWallpaperUri(index, isDarkTheme);
            return BitmapCache.GetOrAdd(uriText, static key =>
            {
                try
                {
                    using var stream = AssetLoader.Open(new Uri(key));
                    return new Bitmap(stream);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "加载现代主题壁纸资源失败: {WallpaperUri}", key);
                    return null;
                }
            });
        }

        /// <summary>
        /// 按指定宽度解码并缓存缩略图或预览图。
        /// </summary>
        public static Bitmap? LoadThumbnail(int index, bool isDarkTheme, int decodeWidth)
        {
            var uriText = BuildWallpaperUri(index, isDarkTheme);
            var cacheKey = $"{uriText}@{decodeWidth}";
            return ThumbnailCache.GetOrAdd(cacheKey, _ =>
            {
                try
                {
                    using var stream = AssetLoader.Open(new Uri(uriText));
                    return Bitmap.DecodeToWidth(stream, decodeWidth, BitmapInterpolationMode.MediumQuality);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "加载现代主题壁纸缩略图失败: {WallpaperUri}", uriText);
                    return null;
                }
            });
        }

        /// <summary>
        /// 构建与原版韩服 2026 启动器一一对应的 12 格资料片壁纸列表。
        /// </summary>
        public static List<ModernWallpaperItem> CreateDefaultItems() =>
        [
            new(1, "重生之境 I"),
            new(2, "重生之境 II"),
            new(3, "苍穹之禁城 I"),
            new(4, "苍穹之禁城 II"),
            new(5, "红莲之狂潮 I"),
            new(6, "红莲之狂潮 II"),
            new(7, "暗影之逆焰 I"),
            new(8, "暗影之逆焰 II"),
            new(9, "晓月之终途 I"),
            new(10, "晓月之终途 II"),
            new(11, "黄金的遗产 I"),
            new(12, "黄金的遗产 II"),
        ];

        private static string BuildWallpaperUri(int index, bool isDarkTheme)
        {
            var clamped = index is >= 1 and <= 12 ? index : 11;
            var prefix = isDarkTheme ? "Dark_BG_" : "Light_BG_";
            return $"avares://XIVLauncherCN/Resources/Modern/Wallpapers/{prefix}{clamped}.jpg";
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
