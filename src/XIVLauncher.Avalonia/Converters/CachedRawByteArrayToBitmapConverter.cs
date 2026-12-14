#nullable enable

using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;

namespace XIVLauncher.Avalonia.Converters
{
    /// <summary>
    /// 现代模式专用带弱引用缓存的字节数组位图转换器：
    /// 同一张活动横幅或公告封面字节数组仅在首次绑定时解码一次，
    /// 后续轮播切换与长列表滚动直接命中缓存，避免在 UI 线程重复解码引发掉帧；
    /// 依托 ConditionalWeakTable 随原始 byte[] 生命周期自动回收，无内存泄漏风险。
    /// </summary>
    public sealed class CachedRawByteArrayToBitmapConverter : IValueConverter
    {
        private sealed class BitmapBox
        {
            public BitmapBox(Bitmap? bitmap)
            {
                Bitmap = bitmap;
            }

            public Bitmap? Bitmap { get; }
        }

        private static readonly ConditionalWeakTable<byte[], BitmapBox> Cache = new();

        public static Bitmap? DecodeCached(byte[]? bytes)
        {
            if (bytes == null || bytes.Length == 0)
                return null;

            if (Cache.TryGetValue(bytes, out var cached))
                return cached.Bitmap;

            Bitmap? decoded = null;
            try
            {
                using var stream = new MemoryStream(bytes, writable: false);
                decoded = new Bitmap(stream);
            }
            catch
            {
                decoded = null;
            }

            Cache.AddOrUpdate(bytes, new BitmapBox(decoded));
            return decoded;
        }

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is byte[] bytes ? DecodeCached(bytes) : null;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
