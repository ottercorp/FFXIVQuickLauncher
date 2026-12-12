#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Serilog;

namespace XIVLauncher.Avalonia.Views
{
    /// <summary>
    /// 现代主题单格壁纸项（对应原版底部 12 格资料片壁纸切换器，同时支持深色与浅色两套图，并缓存高斯模糊版本供毛玻璃材质使用）。
    /// </summary>
    public sealed class ModernWallpaperItem : INotifyPropertyChanged
    {
        // 有界 LRU 缓存：限制大图/模糊图/预览图内存上限并淘汰释放，避免切遍 24 张壁纸导致内存无限增长
        private static readonly BoundedBitmapCache FullWallpaperCache = new(maxEntries: 3, disposeOnEvict: true);
        private static readonly BoundedBitmapCache BlurredCache = new(maxEntries: 3, disposeOnEvict: true);
        private static readonly BoundedBitmapCache PreviewCache = new(maxEntries: 4, disposeOnEvict: true);
        private static readonly BoundedBitmapCache ThumbnailCache = new(maxEntries: 24, disposeOnEvict: false);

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
            return FullWallpaperCache.GetOrAdd(uriText, static key =>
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
        /// 获取指定编号与主题模式下的高斯模糊背景图，用于实时物理毛玻璃卡片的像素对齐采样。
        /// 采用降采样 + 三次可分离盒式模糊（等价高斯模糊）+ 轻微饱和度增强，边缘夹紧零黑边。
        /// </summary>
        public static Bitmap? LoadBlurredWallpaper(int index, bool isDarkTheme)
        {
            var uriText = BuildWallpaperUri(index, isDarkTheme);
            return BlurredCache.GetOrAdd(uriText, static key =>
            {
                try
                {
                    using var stream = AssetLoader.Open(new Uri(key));
                    using var small = Bitmap.DecodeToWidth(stream, 420, BitmapInterpolationMode.MediumQuality);
                    return CreateFrostedBackdropBitmap(small, blurRadius: 11, saturationBoost: 1.18f);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "生成现代主题模糊背景图失败: {WallpaperUri}", key);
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
            var cache = decodeWidth > 96 ? PreviewCache : ThumbnailCache;
            return cache.GetOrAdd(cacheKey, _ =>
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
        /// 清空并释放全部现代壁纸位图缓存（切回传统模式或关闭窗口前调用，须先解绑 UI 图像引用）。
        /// </summary>
        public static void ClearCaches()
        {
            FullWallpaperCache.Clear();
            BlurredCache.Clear();
            PreviewCache.Clear();
            ThumbnailCache.Clear();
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

        /// <summary>
        /// 对降采样后的壁纸执行 3 轮可分离水平+垂直盒式模糊（逼近高斯核）并增强饱和度，
        /// 模拟 Chromium backdrop-filter: blur(15px) saturate(120%) 的磨砂玻璃底层观感。
        /// </summary>
        private static WriteableBitmap CreateFrostedBackdropBitmap(Bitmap source, int blurRadius, float saturationBoost)
        {
            var width = Math.Max(1, source.PixelSize.Width);
            var height = Math.Max(1, source.PixelSize.Height);
            var stride = width * 4;
            var bufferSize = stride * height;

            var srcBytes = new byte[bufferSize];
            var tmpBytes = new byte[bufferSize];

            var handle = GCHandle.Alloc(srcBytes, GCHandleType.Pinned);
            try
            {
                source.CopyPixels(new PixelRect(0, 0, width, height), handle.AddrOfPinnedObject(), bufferSize, stride);
            }
            finally
            {
                handle.Free();
            }

            // 3 轮盒式模糊近似标准高斯模糊，边缘像素使用 Clamp 避免四边出现黑晕
            for (var pass = 0; pass < 3; pass++)
            {
                BoxBlurHorizontal(srcBytes, tmpBytes, width, height, blurRadius);
                BoxBlurVertical(tmpBytes, srcBytes, width, height, blurRadius);
            }

            if (Math.Abs(saturationBoost - 1.0f) > 0.01f)
            {
                ApplySaturationBoost(srcBytes, saturationBoost);
            }

            var output = new WriteableBitmap(
                new PixelSize(width, height),
                new Vector(96, 96),
                PixelFormat.Bgra8888,
                AlphaFormat.Premul);

            using (var fb = output.Lock())
            {
                if (fb.RowBytes == stride)
                {
                    Marshal.Copy(srcBytes, 0, fb.Address, bufferSize);
                }
                else
                {
                    for (var y = 0; y < height; y++)
                    {
                        Marshal.Copy(srcBytes, y * stride, fb.Address + (y * fb.RowBytes), stride);
                    }
                }
            }

            return output;
        }

        private static void BoxBlurHorizontal(byte[] src, byte[] dst, int width, int height, int radius)
        {
            var window = radius * 2 + 1;
            for (var y = 0; y < height; y++)
            {
                var rowOffset = y * width * 4;
                int sumB = 0, sumG = 0, sumR = 0;

                for (var dx = -radius; dx <= radius; dx++)
                {
                    var sx = Math.Clamp(dx, 0, width - 1);
                    var idx = rowOffset + sx * 4;
                    sumB += src[idx];
                    sumG += src[idx + 1];
                    sumR += src[idx + 2];
                }

                for (var x = 0; x < width; x++)
                {
                    var dstIdx = rowOffset + x * 4;
                    dst[dstIdx] = (byte)(sumB / window);
                    dst[dstIdx + 1] = (byte)(sumG / window);
                    dst[dstIdx + 2] = (byte)(sumR / window);
                    dst[dstIdx + 3] = 255;

                    var removeX = Math.Clamp(x - radius, 0, width - 1);
                    var addX = Math.Clamp(x + radius + 1, 0, width - 1);
                    var removeIdx = rowOffset + removeX * 4;
                    var addIdx = rowOffset + addX * 4;

                    sumB += src[addIdx] - src[removeIdx];
                    sumG += src[addIdx + 1] - src[removeIdx + 1];
                    sumR += src[addIdx + 2] - src[removeIdx + 2];
                }
            }
        }

        private static void BoxBlurVertical(byte[] src, byte[] dst, int width, int height, int radius)
        {
            var window = radius * 2 + 1;
            var stride = width * 4;

            for (var x = 0; x < width; x++)
            {
                var colOffset = x * 4;
                int sumB = 0, sumG = 0, sumR = 0;

                for (var dy = -radius; dy <= radius; dy++)
                {
                    var sy = Math.Clamp(dy, 0, height - 1);
                    var idx = sy * stride + colOffset;
                    sumB += src[idx];
                    sumG += src[idx + 1];
                    sumR += src[idx + 2];
                }

                for (var y = 0; y < height; y++)
                {
                    var dstIdx = y * stride + colOffset;
                    dst[dstIdx] = (byte)(sumB / window);
                    dst[dstIdx + 1] = (byte)(sumG / window);
                    dst[dstIdx + 2] = (byte)(sumR / window);
                    dst[dstIdx + 3] = 255;

                    var removeY = Math.Clamp(y - radius, 0, height - 1);
                    var addY = Math.Clamp(y + radius + 1, 0, height - 1);
                    var removeIdx = removeY * stride + colOffset;
                    var addIdx = addY * stride + colOffset;

                    sumB += src[addIdx] - src[removeIdx];
                    sumG += src[addIdx + 1] - src[removeIdx + 1];
                    sumR += src[addIdx + 2] - src[removeIdx + 2];
                }
            }
        }

        private static void ApplySaturationBoost(byte[] pixels, float factor)
        {
            for (var i = 0; i < pixels.Length; i += 4)
            {
                var b = pixels[i];
                var g = pixels[i + 1];
                var r = pixels[i + 2];
                var luma = 0.299f * r + 0.587f * g + 0.114f * b;

                pixels[i] = (byte)Math.Clamp((int)(luma + (b - luma) * factor), 0, 255);
                pixels[i + 1] = (byte)Math.Clamp((int)(luma + (g - luma) * factor), 0, 255);
                pixels[i + 2] = (byte)Math.Clamp((int)(luma + (r - luma) * factor), 0, 255);
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        /// <summary>
        /// 线程安全的有界 LRU 位图缓存，防止切换多张高清壁纸造成非托管图像内存持续累积。
        /// </summary>
        private sealed class BoundedBitmapCache
        {
            private readonly object _syncRoot = new();
            private readonly int _maxEntries;
            private readonly bool _disposeOnEvict;
            private readonly Dictionary<string, LinkedListNode<(string Key, Bitmap? Value)>> _map = new(StringComparer.Ordinal);
            private readonly LinkedList<(string Key, Bitmap? Value)> _lru = new();

            public BoundedBitmapCache(int maxEntries, bool disposeOnEvict)
            {
                _maxEntries = Math.Max(1, maxEntries);
                _disposeOnEvict = disposeOnEvict;
            }

            public Bitmap? GetOrAdd(string key, Func<string, Bitmap?> factory)
            {
                lock (_syncRoot)
                {
                    if (_map.TryGetValue(key, out var existingNode))
                    {
                        _lru.Remove(existingNode);
                        _lru.AddFirst(existingNode);
                        return existingNode.Value.Value;
                    }
                }

                var created = factory(key);
                List<Bitmap>? toDispose = null;
                Bitmap? result;

                lock (_syncRoot)
                {
                    if (_map.TryGetValue(key, out var existingNode))
                    {
                        _lru.Remove(existingNode);
                        _lru.AddFirst(existingNode);
                        result = existingNode.Value.Value;
                        if (created != null && !ReferenceEquals(created, result))
                        {
                            toDispose = [created];
                        }
                    }
                    else
                    {
                        var node = _lru.AddFirst((key, created));
                        _map[key] = node;
                        result = created;

                        while (_lru.Count > _maxEntries)
                        {
                            var last = _lru.Last!;
                            _lru.RemoveLast();
                            _map.Remove(last.Value.Key);
                            if (_disposeOnEvict && last.Value.Value != null)
                            {
                                toDispose ??= new List<Bitmap>();
                                toDispose.Add(last.Value.Value);
                            }
                        }
                    }
                }

                if (toDispose != null)
                {
                    foreach (var bmp in toDispose)
                    {
                        bmp.Dispose();
                    }
                }

                return result;
            }

            public void Clear()
            {
                List<Bitmap>? toDispose = null;
                lock (_syncRoot)
                {
                    foreach (var entry in _lru)
                    {
                        if (entry.Value != null)
                        {
                            toDispose ??= new List<Bitmap>();
                            toDispose.Add(entry.Value);
                        }
                    }

                    _map.Clear();
                    _lru.Clear();
                }

                if (toDispose != null)
                {
                    foreach (var bmp in toDispose)
                    {
                        bmp.Dispose();
                    }
                }
            }
        }
    }
}
