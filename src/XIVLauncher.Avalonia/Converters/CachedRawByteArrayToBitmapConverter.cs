#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;

namespace XIVLauncher.Avalonia.Converters
{
    /// <summary>
    /// 现代模式专用带弱引用缓存与按需降采样的字节数组位图转换器：
    /// 1. 同一张活动横幅或公告封面字节数组按目标宽度仅解码一次，后续轮播与列表滚动零耗时命中缓存；
    /// 2. 支持通过 ConverterParameter 指定最大解码宽度（如 320 / 540），避免 1080p 封面以全分辨率常驻内存；
    /// 3. 依托 ConditionalWeakTable 随原始 byte[] 生命周期自动回收，无内存泄漏风险。
    /// </summary>
    public sealed class CachedRawByteArrayToBitmapConverter : IValueConverter
    {
        private sealed class BitmapBucket
        {
            private readonly object _lock = new();
            private readonly Dictionary<int, Bitmap?> _byWidth = new(2);

            public Bitmap? GetOrDecode(byte[] bytes, int maxDecodeWidth)
            {
                lock (_lock)
                {
                    if (_byWidth.TryGetValue(maxDecodeWidth, out var cached))
                        return cached;
                }

                Bitmap? decoded = null;
                try
                {
                    using var stream = new MemoryStream(bytes, writable: false);
                    decoded = maxDecodeWidth > 0
                        ? Bitmap.DecodeToWidth(stream, maxDecodeWidth, BitmapInterpolationMode.MediumQuality)
                        : new Bitmap(stream);
                }
                catch
                {
                    decoded = null;
                }

                lock (_lock)
                {
                    if (_byWidth.TryGetValue(maxDecodeWidth, out var existing))
                    {
                        decoded?.Dispose();
                        return existing;
                    }

                    _byWidth[maxDecodeWidth] = decoded;
                    return decoded;
                }
            }
        }

        private static readonly ConditionalWeakTable<byte[], BitmapBucket> Cache = new();

        public static Bitmap? DecodeCached(byte[]? bytes, int maxDecodeWidth = 0)
        {
            if (bytes == null || bytes.Length == 0)
                return null;

            var bucket = Cache.GetOrCreateValue(bytes);
            return bucket.GetOrDecode(bytes, maxDecodeWidth);
        }

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is not byte[] bytes || bytes.Length == 0)
                return null;

            var maxWidth = 0;
            if (parameter is int intWidth)
                maxWidth = intWidth;
            else if (parameter is string str && int.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                maxWidth = parsed;

            return DecodeCached(bytes, maxWidth);
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
