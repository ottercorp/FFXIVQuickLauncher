#nullable enable

using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using XIVLauncher.Avalonia.Views;

namespace XIVLauncher.Avalonia.Services
{
    /// <summary>
    /// 现代模式主题与强调色统一控制器：
    /// 1. 维护一套可变共享表面画刷（零重复 new SolidColorBrush），原地修改 Color 即可通知渲染更新；
    /// 2. 通过快照去重将重复刷新降为 O(1) 空操作，仅修改强调色时不触碰壁纸或明暗基础表；
    /// 3. 将 30+ 语义化资源写入逻辑树根部 ResourceDictionary，确保 Popup/Flyout 一致响应。
    /// </summary>
    public sealed class ModernThemeController
    {
        public SolidColorBrush RootBackgroundBrush { get; } = new(Color.Parse("#FF0E0E0E"));

        public LinearGradientBrush TitleBarBackgroundBrush { get; } = new()
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.Parse("#8008080C"), 0.0),
                new GradientStop(Color.Parse("#2E08080C"), 0.6),
                new GradientStop(Color.Parse("#0008080C"), 1.0),
            }
        };

        public SolidColorBrush UtilIconBrush { get; } = new(Color.Parse("#FFB4B4BE"));
        public SolidColorBrush GlassBorderBrush { get; } = new(Color.Parse("#30FFFFFF"));
        public SolidColorBrush LoginSidebarTintBrush { get; } = new(Color.Parse("#B80A0A10"));
        public SolidColorBrush NoticeGlassTintBrush { get; } = new(Color.Parse("#780C0C12"));
        public SolidColorBrush SubPageGlassTintBrush { get; } = new(Color.Parse("#D616161C"));
        public SolidColorBrush SettingsGlassTintBrush { get; } = new(Color.Parse("#DE18181F"));
        public SolidColorBrush SettingsPopupGlassTintBrush { get; } = new(Color.Parse("#BD12121A"));
        public SolidColorBrush DialogGlassTintBrush { get; } = new(Color.Parse("#E216161E"));
        public SolidColorBrush DialogScrimBrush { get; } = new(Color.Parse("#7806060B"));
        public SolidColorBrush SubPageOverlayBrush { get; } = new(Color.Parse("#A808080C"));

        private bool? _appliedIsDark;
        private string? _appliedAccent;

        public int ThemeApplyCount { get; private set; }
        public int AccentApplyCount { get; private set; }

        public void ResetAppliedState()
        {
            _appliedIsDark = null;
            _appliedAccent = null;
        }

        /// <summary>
        /// 按需增量应用明暗主题与强调色，返回本次是否发生了明暗切换或强调色切换。
        /// </summary>
        public (bool ThemeChanged, bool AccentChanged) Apply(IResourceDictionary resources, bool isDark, string accentColor)
        {
            var themeChanged = _appliedIsDark != isDark;
            var accentChanged = !string.Equals(_appliedAccent, accentColor, StringComparison.Ordinal);

            if (!themeChanged && !accentChanged)
                return (false, false);

            if (themeChanged)
            {
                _appliedIsDark = isDark;
                ThemeApplyCount++;
                ApplySurfaceBrushes(isDark);
                ApplyThemePaletteResources(resources, isDark);
            }

            if (themeChanged || accentChanged)
            {
                _appliedAccent = accentColor;
                AccentApplyCount++;
                ApplyAccentResources(resources, isDark, ModernAccentPalette.CreateScheme(accentColor));
            }

            return (themeChanged, accentChanged);
        }

        private void ApplySurfaceBrushes(bool isDark)
        {
            RootBackgroundBrush.Color = isDark ? Color.Parse("#FF0E0E0E") : Color.Parse("#FFFFFFFF");

            if (isDark)
            {
                TitleBarBackgroundBrush.GradientStops[0].Color = Color.Parse("#8008080C");
                TitleBarBackgroundBrush.GradientStops[1].Color = Color.Parse("#2E08080C");
                TitleBarBackgroundBrush.GradientStops[2].Color = Color.Parse("#0008080C");
            }
            else
            {
                TitleBarBackgroundBrush.GradientStops[0].Color = Color.Parse("#88FFFFFF");
                TitleBarBackgroundBrush.GradientStops[1].Color = Color.Parse("#36FFFFFF");
                TitleBarBackgroundBrush.GradientStops[2].Color = Color.Parse("#00FFFFFF");
            }

            UtilIconBrush.Color = isDark ? Color.Parse("#FFB4B4BE") : Color.Parse("#FF52525E");
            GlassBorderBrush.Color = isDark ? Color.Parse("#30FFFFFF") : Color.Parse("#24000000");
            LoginSidebarTintBrush.Color = isDark ? Color.Parse("#B80A0A10") : Color.Parse("#CCF2F3F7");
            NoticeGlassTintBrush.Color = isDark ? Color.Parse("#780C0C12") : Color.Parse("#9CEEEFF4");
            SubPageGlassTintBrush.Color = isDark ? Color.Parse("#D616161C") : Color.Parse("#E0F4F5F8");
            SettingsGlassTintBrush.Color = isDark ? Color.Parse("#DE18181F") : Color.Parse("#E6F4F5F8");
            SettingsPopupGlassTintBrush.Color = isDark ? Color.Parse("#BD12121A") : Color.Parse("#DBF0F1F6");
            DialogGlassTintBrush.Color = isDark ? Color.Parse("#E216161E") : Color.Parse("#ECF4F5F8");
            DialogScrimBrush.Color = isDark ? Color.Parse("#7806060B") : Color.Parse("#5C0E1018");
            SubPageOverlayBrush.Color = isDark ? Color.Parse("#A808080C") : Color.Parse("#B8F4F5F8");
        }

        private static void ApplyThemePaletteResources(IResourceDictionary resources, bool isDark)
        {
            resources["ModernIsDarkTheme"] = isDark;

            if (isDark)
            {
                SetResourceBrush(resources, "ModernTextPrimaryBrush", "#FFFFFFFF");
                SetResourceBrush(resources, "ModernTextSecondaryBrush", "#FFD2D2DC");
                SetResourceBrush(resources, "ModernTextMutedBrush", "#FF9090A0");
                SetResourceBrush(resources, "ModernInputBgBrush", "#AD111117");
                SetResourceBrush(resources, "ModernInputHoverBgBrush", "#C9181821");
                SetResourceBrush(resources, "ModernInputFocusBgBrush", "#E014141C");
                SetResourceBrush(resources, "ModernInputBorderBrush", "#33FFFFFF");
                SetResourceBrush(resources, "ModernInputHoverBorderBrush", "#59FFFFFF");
                SetResourceBrush(resources, "ModernSettingsInputBgBrush", "#14FFFFFF");
                SetResourceBrush(resources, "ModernSettingsInputHoverBgBrush", "#20FFFFFF");
                SetResourceBrush(resources, "ModernSettingsInputFocusBgBrush", "#26FFFFFF");
                SetResourceBrush(resources, "ModernSettingsInputBorderBrush", "#16FFFFFF");
                SetResourceBrush(resources, "ModernSettingsInputHoverBorderBrush", "#30FFFFFF");
                SetResourceBrush(resources, "ModernSettingsPopupGlassTintBrush", "#BD12121A");
                SetResourceBrush(resources, "ModernPopupBgBrush", "#FF181820");
                SetResourceBrush(resources, "ModernPopupBorderBrush", "#FF383846");
                SetResourceBrush(resources, "ModernSidebarBgBrush", "#BA121218");
                SetResourceBrush(resources, "ModernHoverBgBrush", "#1CFFFFFF");
                SetResourceBrush(resources, "ModernSecondaryBtnBgBrush", "#1FFFFFFF");
                SetResourceBrush(resources, "ModernSecondaryBtnHoverBgBrush", "#30FFFFFF");
                SetResourceBrush(resources, "ModernSeparatorBrush", "#20FFFFFF");
                SetResourceBrush(resources, "ModernScrollThumbBrush", "#4DFFFFFF");
                SetResourceBrush(resources, "ModernToggleOffBrush", "#29FFFFFF");
                SetResourceBrush(resources, "ModernToggleKnobOffBrush", "#FFE0E0E8");
                SetResourceBrush(resources, "ModernActivityUrgentBrush", "#FFFF9D5C");
                SetResourceBrush(resources, "ModernActivityUrgentBgBrush", "#26FF8A4C");
                SetResourceBrush(resources, "ModernActivityUpcomingBrush", "#FFB197FF");
                SetResourceBrush(resources, "ModernActivityUpcomingBgBrush", "#247C4BFF");
                SetResourceBrush(resources, "ModernNoticeFollowUpBrush", "#FFFFC857");
                SetResourceBrush(resources, "ModernNoticeImportantBrush", "#FFFF6B70");
                SetResourceBrush(resources, "ModernNoticeDateBrush", "#FFA8A8B8");
                SetResourceBrush(resources, "ModernDialogGlassTintBrush", "#E216161E");
                SetResourceBrush(resources, "ModernDialogScrimBrush", "#7806060B");
                SetResourceBrush(resources, "ModernDialogSuccessFgBrush", "#FF34D399");
                SetResourceBrush(resources, "ModernDialogSuccessBgBrush", "#1F10B981");
                SetResourceBrush(resources, "ModernDialogSuccessBorderBrush", "#3B10B981");
                SetResourceBrush(resources, "ModernDialogWarningFgBrush", "#FFFFC857");
                SetResourceBrush(resources, "ModernDialogWarningBgBrush", "#22FFC857");
                SetResourceBrush(resources, "ModernDialogWarningBorderBrush", "#40FFC857");
                SetResourceBrush(resources, "ModernDialogErrorFgBrush", "#FFFF6B70");
                SetResourceBrush(resources, "ModernDialogErrorBgBrush", "#22FF5B7B");
                SetResourceBrush(resources, "ModernDialogErrorBorderBrush", "#40FF5B7B");
                resources["ModernDialogCardShadow"] = BoxShadows.Parse("0 20 48 0 #8A000000");
            }
            else
            {
                SetResourceBrush(resources, "ModernTextPrimaryBrush", "#FF141418");
                SetResourceBrush(resources, "ModernTextSecondaryBrush", "#FF464652");
                SetResourceBrush(resources, "ModernTextMutedBrush", "#FF6E6E7C");
                SetResourceBrush(resources, "ModernInputBgBrush", "#D6FFFFFF");
                SetResourceBrush(resources, "ModernInputHoverBgBrush", "#EBFFFFFF");
                SetResourceBrush(resources, "ModernInputFocusBgBrush", "#FFFFFFFF");
                SetResourceBrush(resources, "ModernInputBorderBrush", "#29000000");
                SetResourceBrush(resources, "ModernInputHoverBorderBrush", "#4D000000");
                SetResourceBrush(resources, "ModernSettingsInputBgBrush", "#0E000000");
                SetResourceBrush(resources, "ModernSettingsInputHoverBgBrush", "#17000000");
                SetResourceBrush(resources, "ModernSettingsInputFocusBgBrush", "#E6FFFFFF");
                SetResourceBrush(resources, "ModernSettingsInputBorderBrush", "#14000000");
                SetResourceBrush(resources, "ModernSettingsInputHoverBorderBrush", "#29000000");
                SetResourceBrush(resources, "ModernSettingsPopupGlassTintBrush", "#DBF0F1F6");
                SetResourceBrush(resources, "ModernPopupBgBrush", "#FFFFFFFF");
                SetResourceBrush(resources, "ModernPopupBorderBrush", "#FFD2D2DC");
                SetResourceBrush(resources, "ModernSidebarBgBrush", "#CCFFFFFF");
                SetResourceBrush(resources, "ModernHoverBgBrush", "#1A000000");
                SetResourceBrush(resources, "ModernSecondaryBtnBgBrush", "#14000000");
                SetResourceBrush(resources, "ModernSecondaryBtnHoverBgBrush", "#22000000");
                SetResourceBrush(resources, "ModernSeparatorBrush", "#1C000000");
                SetResourceBrush(resources, "ModernScrollThumbBrush", "#40000000");
                SetResourceBrush(resources, "ModernToggleOffBrush", "#24000000");
                SetResourceBrush(resources, "ModernToggleKnobOffBrush", "#FFFFFFFF");
                SetResourceBrush(resources, "ModernActivityUrgentBrush", "#FFD45B12");
                SetResourceBrush(resources, "ModernActivityUrgentBgBrush", "#1EE06E28");
                SetResourceBrush(resources, "ModernActivityUpcomingBrush", "#FF6232E6");
                SetResourceBrush(resources, "ModernActivityUpcomingBgBrush", "#1A7C4BFF");
                SetResourceBrush(resources, "ModernNoticeFollowUpBrush", "#FFB26A00");
                SetResourceBrush(resources, "ModernNoticeImportantBrush", "#FFD92D35");
                SetResourceBrush(resources, "ModernNoticeDateBrush", "#FF4A4A58");
                SetResourceBrush(resources, "ModernDialogGlassTintBrush", "#ECF4F5F8");
                SetResourceBrush(resources, "ModernDialogScrimBrush", "#5C0E1018");
                SetResourceBrush(resources, "ModernDialogSuccessFgBrush", "#FF059669");
                SetResourceBrush(resources, "ModernDialogSuccessBgBrush", "#1A059669");
                SetResourceBrush(resources, "ModernDialogSuccessBorderBrush", "#33059669");
                SetResourceBrush(resources, "ModernDialogWarningFgBrush", "#FFB26A00");
                SetResourceBrush(resources, "ModernDialogWarningBgBrush", "#1AD97706");
                SetResourceBrush(resources, "ModernDialogWarningBorderBrush", "#33D97706");
                SetResourceBrush(resources, "ModernDialogErrorFgBrush", "#FFD92D35");
                SetResourceBrush(resources, "ModernDialogErrorBgBrush", "#1AD92D35");
                SetResourceBrush(resources, "ModernDialogErrorBorderBrush", "#33D92D35");
                resources["ModernDialogCardShadow"] = BoxShadows.Parse("0 18 42 0 #34000000");
            }
        }

        private static void ApplyAccentResources(IResourceDictionary resources, bool isDark, ModernAccentScheme accent)
        {
            SetResourceBrush(resources, "ModernSelectedBgBrush", accent.SelectedBackground(isDark));
            SetResourceBrush(resources, "ModernAccentBrush", accent.Base);
            SetResourceBrush(resources, "ModernAccentOnColorBrush", accent.OnColor);
            SetResourceBrush(resources, "ModernLoginSubmitOnColorBrush", ModernAccentPalette.GetContrastColor(Color.Parse("#FF03C75A")));
            SetResourceBrush(resources, "ModernAccentLinkBrush", isDark ? accent.Bright : accent.Link);
            SetResourceBrush(resources, "ModernDialogInfoFgBrush", isDark ? accent.Bright : accent.Link);
            SetResourceBrush(resources, "ModernDialogInfoBgBrush", WithAlpha(accent.Base, isDark ? (byte)0x24 : (byte)0x1A));
            SetResourceBrush(resources, "ModernDialogInfoBorderBrush", WithAlpha(accent.Base, isDark ? (byte)0x42 : (byte)0x34));
            SetResourceBrush(resources, "ModernAccentFocusBrush", accent.Focus);
            SetResourceBrush(resources, "ModernAccentActiveBgBrush", accent.ActiveBackground);
            SetResourceBrush(resources, "ModernAccentActiveHoverBgBrush", accent.ActiveBackgroundHover);
            SetResourceBrush(resources, "ModernAccentPlayBorderBrush", accent.PlayBorder);
            SetResourceBrush(resources, "ModernAccentPlayHoverBorderBrush", accent.PlayBorderHover);

            SetResourceGradientBrush(resources, "ModernAccentGradientBrush", accent.GradientStart, accent.GradientMid, accent.GradientEnd);
            SetResourceFlowRadialBrush(resources, "ModernAccentPlayFlowUpperBrush", accent.PlayFlowLight, 0xD9, 0x52);
            SetResourceFlowRadialBrush(resources, "ModernAccentPlayFlowLowerBrush", accent.PlayFlowDark, 0xCC, 0x4D);
            SetResourceRadialBrush(resources, "ModernAccentAuroraPrimaryBrush", accent.AuroraPrimary, WithAlpha(accent.AuroraPrimary, 0));
            SetResourceRadialBrush(resources, "ModernAccentAuroraSecondaryBrush", accent.AuroraSecondary, WithAlpha(accent.AuroraSecondary, 0));

            resources["ModernAccentButtonShadow"] = BoxShadows.Parse($"0 4 14 0 {ToHex(accent.ButtonShadowColor)}");
            resources["ModernAccentPlayShadow"] = BoxShadows.Parse($"0 6 22 0 {ToHex(accent.PlayShadowColor)}");
        }

        private static Color WithAlpha(Color color, byte alpha) =>
            Color.FromArgb(alpha, color.R, color.G, color.B);

        private static string ToHex(Color color) =>
            $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";

        private static void SetResourceBrush(IResourceDictionary resources, string key, string hexColor) =>
            SetResourceBrush(resources, key, Color.Parse(hexColor));

        private static void SetResourceBrush(IResourceDictionary resources, string key, Color color)
        {
            if (resources.TryGetValue(key, out var existing) && existing is SolidColorBrush mutableBrush)
            {
                mutableBrush.Color = color;
            }
            else
            {
                resources[key] = new SolidColorBrush(color);
            }
        }

        private static void SetResourceGradientBrush(IResourceDictionary resources, string key, Color start, Color middle, Color end)
        {
            if (resources.TryGetValue(key, out var existing)
                && existing is LinearGradientBrush gradient
                && gradient.GradientStops.Count >= 3)
            {
                gradient.GradientStops[0].Color = start;
                gradient.GradientStops[1].Color = middle;
                gradient.GradientStops[2].Color = end;
                return;
            }

            var fallback = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
            };
            fallback.GradientStops.Add(new GradientStop(start, 0.0));
            fallback.GradientStops.Add(new GradientStop(middle, 0.45));
            fallback.GradientStops.Add(new GradientStop(end, 1.0));
            resources[key] = fallback;
        }

        private static void SetResourceFlowRadialBrush(IResourceDictionary resources, string key, Color color, byte centerAlpha, byte midAlpha)
        {
            if (resources.TryGetValue(key, out var existing)
                && existing is RadialGradientBrush gradient
                && gradient.GradientStops.Count >= 3)
            {
                gradient.GradientStops[0].Color = WithAlpha(color, centerAlpha);
                gradient.GradientStops[1].Color = WithAlpha(color, midAlpha);
                gradient.GradientStops[2].Color = WithAlpha(color, 0);
            }
        }

        private static void SetResourceRadialBrush(IResourceDictionary resources, string key, Color centerColor, Color edgeColor)
        {
            if (resources.TryGetValue(key, out var existing)
                && existing is RadialGradientBrush gradient
                && gradient.GradientStops.Count >= 2)
            {
                gradient.GradientStops[0].Color = centerColor;
                gradient.GradientStops[1].Color = edgeColor;
            }
        }
    }
}
