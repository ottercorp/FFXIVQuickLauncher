#nullable enable

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using XIVLauncher.Avalonia.Motion;
using XIVLauncher.Services;
using XIVLauncher.Settings;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Services
{
    /// <summary>
    /// 现代模式独立弹窗与进度窗统一主题装配器：
    /// 1. 仅在当前启用现代界面风格时生效，不干涉传统模式任何窗口；
    /// 2. 启用系统级毛玻璃（AcrylicBlur / Blur）以实时虚化底层界面，避免半透明直接透字相撞；系统关闭透明效果时自动回退为不透明深浅色表面；
    /// 3. 为泛化标题（如 “XIVLauncherCN” / “XIVLauncher Error”）按弹窗内容自动解析更贴切的中文标题。
    /// </summary>
    public static class ModernWindowTheme
    {
        private static readonly WindowTransparencyLevel[] PreferredBlurLevels =
        [
            WindowTransparencyLevel.AcrylicBlur,
            WindowTransparencyLevel.Blur,
            WindowTransparencyLevel.None,
        ];

        /// <summary>
        /// 返回当前持久化设置是否启用了现代界面风格。
        /// </summary>
        public static bool IsModernActive() =>
            LauncherAppState.Settings?.UiStyle == LauncherUiStyle.Modern;

        /// <summary>
        /// 为独立现代弹窗注入现代模式语义画刷、强调色与系统级毛玻璃窗口属性。
        /// </summary>
        public static void Apply(Window window)
        {
            if (window == null)
                throw new ArgumentNullException(nameof(window));

            var isDark = LauncherAppState.Settings?.ModernThemeMode != ModernThemeMode.Light;
            var accent = ModernAccentColors.Normalize(LauncherAppState.Settings?.ModernAccentColor);

            var controller = new ModernThemeController();
            controller.Apply(window.Resources, isDark, accent);

            var surfaceBrush = new SolidColorBrush(ResolveSurfaceColor(isDark, hasBlur: false));
            var headerBgBrush = new SolidColorBrush(Color.Parse(isDark ? "#12FFFFFF" : "#0A000000"));
            var borderBrush = new SolidColorBrush(Color.Parse(isDark ? "#26FFFFFF" : "#1C000000"));
            var progressTrackBrush = new SolidColorBrush(Color.Parse(isDark ? "#1EFFFFFF" : "#18000000"));
            var popupTintBrush = new SolidColorBrush(Color.Parse(isDark ? "#F51A1A22" : "#F7F6F7FA"));
            var sheenBrush = CreateSheenBrush(isDark);

            window.Resources["ModernDialogSurfaceBrush"] = surfaceBrush;
            window.Resources["ModernDialogHeaderBgBrush"] = headerBgBrush;
            window.Resources["ModernDialogBorderBrush"] = borderBrush;
            window.Resources["ModernProgressTrackBrush"] = progressTrackBrush;
            window.Resources["ModernSettingsPopupGlassTintBrush"] = popupTintBrush;
            window.Resources["ModernDialogSheenBrush"] = sheenBrush;

            // Windows 使用 BorderOnly + ExtendClientArea + Win11 原生圆角与投影，让系统 Acrylic 毛玻璃严格贴合圆角窗口，不留矩形毛边；
            // 非 Windows 平台保留透明无边框 + 内嵌圆角与阴影。
            if (OperatingSystem.IsWindows())
            {
                window.WindowDecorations = WindowDecorations.BorderOnly;
                window.ExtendClientAreaToDecorationsHint = true;
                Win32Properties.SetWindowCornerPreference(window, Win32Properties.WindowCornerPreference.Round);

                window.Resources["ModernDialogOuterPadding"] = new Thickness(0);
                window.Resources["ModernDialogCornerRadius"] = new CornerRadius(0);
                window.Resources["ModernDialogBorderThickness"] = new Thickness(0);
                window.Resources["ModernDialogShadow"] = BoxShadows.Parse("0 0 0 0 #00000000");
            }
            else
            {
                window.Resources["ModernDialogOuterPadding"] = new Thickness(14);
                window.Resources["ModernDialogCornerRadius"] = new CornerRadius(10);
                window.Resources["ModernDialogBorderThickness"] = new Thickness(1);
                window.Resources["ModernDialogShadow"] = BoxShadows.Parse(
                    isDark ? "0 14 32 0 #70000000" : "0 12 28 0 #2E000000");
            }

            window.TransparencyLevelHint = PreferredBlurLevels;
            window.Background = Brushes.Transparent;
            window.TransparencyBackgroundFallback = new SolidColorBrush(
                Color.Parse(isDark ? "#FF181820" : "#FFF6F7FA"));

            void SyncSurfaceForTransparency()
            {
                var level = window.ActualTransparencyLevel;
                var hasBlur = level == WindowTransparencyLevel.AcrylicBlur || level == WindowTransparencyLevel.Blur;
                surfaceBrush.Color = ResolveSurfaceColor(isDark, hasBlur);
            }

            SyncSurfaceForTransparency();
            window.PropertyChanged += (_, e) =>
            {
                if (e.Property == TopLevel.ActualTransparencyLevelProperty)
                    SyncSurfaceForTransparency();
            };

            window.Classes.Set("modern-reduced-motion", ModernMotion.IsReducedMotion);
        }

        /// <summary>
        /// 为现代模式消息框解析语义明确的顶部标题：
        /// 当调用方已传入具体业务标题时原样保留；若仅为泛化的 “XIVLauncherCN”/“XIVLauncher Error” 等，则按弹窗内容与图标生成对应标题。
        /// </summary>
        public static string ResolveDialogTitle(CustomMessageBoxViewModel viewModel)
        {
            if (viewModel == null)
                return "提示";

            var rawCaption = viewModel.Caption?.Trim() ?? string.Empty;
            if (!IsGenericCaption(rawCaption))
                return rawCaption;

            var message = viewModel.MessageText ?? string.Empty;

            // 1. 游戏文件完整性校验相关弹窗
            if (viewModel.ShowReportLinks)
                return "游戏完整性警告";

            if (ContainsAny(message, "完整性", "integrity", "参考报告", "reference report", "参考文件", "reference files", "修改或损坏", "modified or corrupted", "游戏安装似乎有效", "game install seems to be valid"))
            {
                return viewModel.Icon switch
                {
                    DialogIcon.Warning => "游戏完整性警告",
                    DialogIcon.Error => "游戏完整性检查失败",
                    _ => "游戏完整性检查",
                };
            }

            // 2. 故障排除日志打包
            if (ContainsAny(message, "故障排除", "troubleshooting", "日志包", "troubleshooting.zip"))
                return "日志打包";

            // 3. 桌面快捷方式
            if (ContainsAny(message, "快捷方式", "shortcut"))
                return viewModel.Icon == DialogIcon.Error ? "创建快捷方式失败" : "桌面快捷方式";

            // 4. 壁纸与图片设置
            if (ContainsAny(message, "壁纸", "图片", "wallpaper"))
                return viewModel.Icon == DialogIcon.Error ? "背景壁纸错误" : "背景壁纸";

            // 5. Dalamud / 卫月组件
            if (ContainsAny(message, "Dalamud", "卫月", "staging key", "测试密钥"))
            {
                return viewModel.Icon switch
                {
                    DialogIcon.Error => "Dalamud 错误",
                    DialogIcon.Warning => "Dalamud 警告",
                    _ => "Dalamud 提示",
                };
            }

            // 6. 目录与路径校验
            if (ContainsAny(message, "路径", "目录", "path", "folder"))
                return viewModel.Icon == DialogIcon.Error ? "路径设置错误" : "路径设置提示";

            // 7. 更新与补丁
            if (ContainsAny(message, "补丁", "更新", "patch", "update"))
            {
                return viewModel.Icon switch
                {
                    DialogIcon.Error => "更新失败",
                    DialogIcon.Warning => "更新警告",
                    DialogIcon.Question => "更新确认",
                    _ => "更新提示",
                };
            }

            // 8. 登录与账号凭据
            if (ContainsAny(message, "登录", "账号", "密码", "凭据", "login", "account", "credential"))
            {
                return viewModel.Icon switch
                {
                    DialogIcon.Error => "登录失败",
                    DialogIcon.Warning => "登录警告",
                    DialogIcon.Question => "登录确认",
                    _ => "登录提示",
                };
            }

            // 9. 按图标兜底
            return viewModel.Icon switch
            {
                DialogIcon.Error => "发生错误",
                DialogIcon.Warning => "警告",
                DialogIcon.Question => "请确认",
                _ => "提示",
            };
        }

        private static bool IsGenericCaption(string caption)
        {
            if (string.IsNullOrEmpty(caption))
                return true;

            return caption.Equals("XIVLauncherCN", StringComparison.OrdinalIgnoreCase)
                || caption.Equals("XIVLauncher", StringComparison.OrdinalIgnoreCase)
                || caption.Equals("XIVLauncher Error", StringComparison.OrdinalIgnoreCase)
                || caption.Equals("XIVLauncherCN Error", StringComparison.OrdinalIgnoreCase)
                || caption.Equals("XIVLauncher Problem", StringComparison.OrdinalIgnoreCase)
                || caption.Equals("XIVLauncherCN Problem", StringComparison.OrdinalIgnoreCase)
                || caption.Equals("XIVLauncher Warning", StringComparison.OrdinalIgnoreCase)
                || caption.Equals("Error", StringComparison.OrdinalIgnoreCase);
        }

        private static bool ContainsAny(string text, params string[] keywords)
        {
            foreach (var keyword in keywords)
            {
                if (text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static Color ResolveSurfaceColor(bool isDark, bool hasBlur)
        {
            // 开启系统毛玻璃时使用通透磨砂着色，让柔和虚化的背景自然渗透；
            // 未开启系统模糊时回退为完全不透明底色，彻底避免下方清晰文字透出相撞。
            if (hasBlur)
                return Color.Parse(isDark ? "#BA14141C" : "#D4F4F5F8");

            return Color.Parse(isDark ? "#FF181820" : "#FFF6F7FA");
        }

        private static LinearGradientBrush CreateSheenBrush(bool isDark)
        {
            return isDark
                ? new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(0.25, 1, RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(Color.FromArgb(24, 255, 255, 255), 0.0),
                        new GradientStop(Color.FromArgb(6, 255, 255, 255), 0.32),
                        new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.72),
                    },
                }
                : new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(0.25, 1, RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(Color.FromArgb(95, 255, 255, 255), 0.0),
                        new GradientStop(Color.FromArgb(28, 255, 255, 255), 0.35),
                        new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.75),
                    },
                };
        }
    }
}
