#nullable enable

using System;
using System.Globalization;
using System.IO;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace XIVLauncher.Avalonia.Converters
{
    public sealed class ByteArrayToBitmapConverter : IValueConverter
    {
        private static readonly Uri DefaultProfileUri =
            new("avares://XIVLauncherCN.Avalonia/Resources/defaultprofile.png");

        private static readonly Lazy<Bitmap> DefaultProfileImage = new(() =>
        {
            using var stream = AssetLoader.Open(DefaultProfileUri);
            return new Bitmap(stream);
        });

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is byte[] bytes && bytes.Length > 0)
            {
                try
                {
                    using var stream = new MemoryStream(bytes);
                    return new Bitmap(stream);
                }
                catch
                {
                    return DefaultProfileImage.Value;
                }
            }

            return DefaultProfileImage.Value;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
