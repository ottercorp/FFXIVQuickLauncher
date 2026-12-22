#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using XIVLauncher.Settings;

namespace XIVLauncher.Avalonia.Views
{
    public sealed record ModernAccentPreset(string Hex, Color Color);

    public sealed record ModernAccentScheme(
        Color Base,
        Color Bright,
        Color Link,
        Color GradientStart,
        Color GradientMid,
        Color GradientEnd,
        Color Focus,
        Color ActiveBackground,
        Color ActiveBackgroundHover,
        Color PlayBorder,
        Color PlayBorderHover,
        Color AuroraPrimary,
        Color AuroraSecondary,
        Color PlayFlowLight,
        Color PlayFlowDark)
    {
        public Color OnColor => ModernAccentPalette.GetContrastColor(Base);

        public Color SelectedBackground(bool isDark) =>
            ModernAccentPalette.WithAlpha(Base, isDark ? (byte)0x33 : (byte)0x21);

        public Color ButtonShadowColor => ModernAccentPalette.WithAlpha(GradientEnd, 0x55);

        public Color PlayShadowColor => ModernAccentPalette.WithAlpha(GradientEnd, 0x78);
    }

    /// <summary>
    /// 现代界面品牌强调色的唯一数据源：选择一个基础色，所有悬停、渐变、焦点、选中态与极光光晕色均由它派生。
    /// </summary>
    public static class ModernAccentPalette
    {
        public static IReadOnlyList<ModernAccentPreset> Presets { get; } =
        [
            new("#7748F5", Color.Parse("#FF7748F5")),
            new("#397DEC", Color.Parse("#FF397DEC")),
            new("#0FA4BE", Color.Parse("#FF0FA4BE")),
            new("#17A576", Color.Parse("#FF17A576")),
            new("#5C9013", Color.Parse("#FF5C9013")),
            new("#DE9315", Color.Parse("#FFDE9315")),
            new("#E54141", Color.Parse("#FFE54141")),
            new("#E24593", Color.Parse("#FFE24593")),
            new("#78716C", Color.Parse("#FF78716C")),
            new("#64748B", Color.Parse("#FF64748B")),
        ];

        public static Color ResolveBaseColor(string? accentColor) =>
            Color.Parse(ModernAccentColors.Normalize(accentColor));

        public static string FormatHex(Color color) =>
            $"#{color.R:X2}{color.G:X2}{color.B:X2}";

        private static readonly Color DarkForeground = Color.Parse("#FF17171D");

        // 彩色强调按钮优先使用白字，仅在背景很浅、白字对比度低于 2:1 时才切换深色。
        private const double MinimumLightTextContrast = 2.0;

        public static Color GetContrastColor(Color color) =>
            GetContrastRatio(color, Colors.White) >= MinimumLightTextContrast ? Colors.White : DarkForeground;

        private static double GetContrastRatio(Color first, Color second)
        {
            var firstLuminance = GetRelativeLuminance(first);
            var secondLuminance = GetRelativeLuminance(second);
            var lighter = Math.Max(firstLuminance, secondLuminance);
            var darker = Math.Min(firstLuminance, secondLuminance);
            return (lighter + 0.05) / (darker + 0.05);
        }

        private static double GetRelativeLuminance(Color color) =>
            0.2126 * ToLinear(color.R) + 0.7152 * ToLinear(color.G) + 0.0722 * ToLinear(color.B);

        private static double ToLinear(byte channel)
        {
            var srgb = channel / 255.0;
            return srgb <= 0.04045 ? srgb / 12.92 : Math.Pow((srgb + 0.055) / 1.055, 2.4);
        }

        public static ModernAccentScheme CreateScheme(string? accentColor)
        {
            var baseColor = ResolveBaseColor(accentColor);
            var (h, s, l) = ToHsl(baseColor);

            var bright = FromHsl(h, s, l + 0.094);
            var link = FromHsl(h, s * 0.78, l * 0.85);
            var gradientStart = FromHsl(h, s, l + 0.037);
            var gradientMid = FromHsl(h, s, l - 0.051);
            var gradientEnd = FromHsl(h, s, l - 0.096);
            var focus = WithAlpha(baseColor, 0x66);
            var activeBackground = WithAlpha(baseColor, 0x52);
            var activeBackgroundHover = WithAlpha(baseColor, 0x6B);
            var playBorder = WithAlpha(FromHsl(h + 6.1, s, 0.853), 0x66);
            var playBorderHover = WithAlpha(FromHsl(h + 9.6, s, 0.90), 0x99);
            var auroraPrimary = FromHsl(h + 17.3, s, l + 0.108);
            var auroraSecondary = FromHsl(h + 52.3, s * 0.74, l * 0.97);
            var playFlowLight = FromHsl(h + 9.0, s * 0.72, Math.Min(l + 0.15, 0.74));
            var playFlowDark = FromHsl(h + 9.0, Math.Min(s * 1.08, 1.0), Math.Max(l - 0.10, 0.20));

            return new ModernAccentScheme(
                baseColor,
                bright,
                link,
                gradientStart,
                gradientMid,
                gradientEnd,
                focus,
                activeBackground,
                activeBackgroundHover,
                playBorder,
                playBorderHover,
                auroraPrimary,
                auroraSecondary,
                playFlowLight,
                playFlowDark);
        }

        internal static Color WithAlpha(Color color, byte alpha) =>
            Color.FromArgb(alpha, color.R, color.G, color.B);

        private static (double H, double S, double L) ToHsl(Color color)
        {
            var r = color.R / 255.0;
            var g = color.G / 255.0;
            var b = color.B / 255.0;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            var l = (max + min) / 2.0;

            if (Math.Abs(max - min) < 1e-9)
                return (0, 0, l);

            var d = max - min;
            var s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
            double h;

            if (Math.Abs(max - r) < 1e-9)
                h = (g - b) / d + (g < b ? 6.0 : 0.0);
            else if (Math.Abs(max - g) < 1e-9)
                h = (b - r) / d + 2.0;
            else
                h = (r - g) / d + 4.0;

            return (h * 60.0, s, l);
        }

        private static Color FromHsl(double hueDegrees, double saturation, double lightness, byte alpha = 255)
        {
            var h = ((hueDegrees % 360.0) + 360.0) % 360.0 / 360.0;
            var s = Math.Clamp(saturation, 0.0, 1.0);
            var l = Math.Clamp(lightness, 0.0, 1.0);

            if (s < 1e-9)
            {
                var gray = ToByte(l);
                return Color.FromArgb(alpha, gray, gray, gray);
            }

            var q = l < 0.5 ? l * (1.0 + s) : l + s - l * s;
            var p = 2.0 * l - q;

            return Color.FromArgb(
                alpha,
                ToByte(HueToRgb(p, q, h + 1.0 / 3.0)),
                ToByte(HueToRgb(p, q, h)),
                ToByte(HueToRgb(p, q, h - 1.0 / 3.0)));
        }

        private static double HueToRgb(double p, double q, double t)
        {
            if (t < 0.0)
                t += 1.0;
            if (t > 1.0)
                t -= 1.0;
            if (t < 1.0 / 6.0)
                return p + (q - p) * 6.0 * t;
            if (t < 0.5)
                return q;
            if (t < 2.0 / 3.0)
                return p + (q - p) * (2.0 / 3.0 - t) * 6.0;

            return p;
        }

        private static byte ToByte(double value) =>
            (byte)Math.Clamp(Math.Round(value * 255.0), 0.0, 255.0);
    }

    /// <summary>
    /// 设置页预设主题色按钮项。
    /// </summary>
    public sealed class ModernAccentColorItem : INotifyPropertyChanged
    {
        private bool _isSelected;

        private ModernAccentColorItem(ModernAccentPreset preset)
        {
            Hex = preset.Hex;
            Brush = new SolidColorBrush(preset.Color);
            CheckBrush = new SolidColorBrush(ModernAccentPalette.GetContrastColor(preset.Color));
        }

        public string Hex { get; }

        public IBrush Brush { get; }

        public IBrush CheckBrush { get; }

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

        public event PropertyChangedEventHandler? PropertyChanged;

        public static List<ModernAccentColorItem> CreatePresetItems()
        {
            var items = new List<ModernAccentColorItem>(ModernAccentPalette.Presets.Count);
            foreach (var preset in ModernAccentPalette.Presets)
                items.Add(new ModernAccentColorItem(preset));

            return items;
        }

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
