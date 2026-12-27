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
    /// 现代模式消息弹窗的语义视觉色调（与深浅主题及强调色协调，替代刺眼的原生 RGB 色）。
    /// </summary>
    public enum ModernDialogTone
    {
        None,
        Information,
        Success,
        Question,
        Warning,
        Error,
    }

    /// <summary>
    /// 现代模式独立弹窗与进度窗统一主题装配器：
    /// 1. 仅在当前启用现代界面风格时生效，不干涉传统模式任何窗口；
    /// 2. 启用系统级毛玻璃（AcrylicBlur / Blur）并叠加克制的玻璃顶边高光与描边，避免平庸灰块；系统关闭透明时回退为高对比深浅底色；
    /// 3. 为泛化标题（如 “XIVLauncherCN” / “XIVLauncher Error”）按弹窗内容自动解析更贴切的中文标题与语义状态。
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
            var borderBrush = new SolidColorBrush(Color.Parse(isDark ? "#24FFFFFF" : "#1A000000"));
            var progressTrackBrush = new SolidColorBrush(Color.Parse(isDark ? "#1EFFFFFF" : "#18000000"));
            var popupTintBrush = new SolidColorBrush(Color.Parse(isDark ? "#F51A1A22" : "#F7F6F7FA"));
            var topHighlightBrush = CreateTopHighlightBrush(isDark);

            window.Resources["ModernDialogSurfaceBrush"] = surfaceBrush;
            window.Resources["ModernDialogBorderBrush"] = borderBrush;
            window.Resources["ModernProgressTrackBrush"] = progressTrackBrush;
            window.Resources["ModernSettingsPopupGlassTintBrush"] = popupTintBrush;
            window.Resources["ModernDialogTopHighlightBrush"] = topHighlightBrush;

            // Windows 11 原生 BorderOnly 已带圆角与 1px DWM 描边，避免叠加直角内边框导致四角裁切锯齿；
            // Windows 10 保留 1px 直角细描边，非 Windows 平台保留透明无边框 + 10px 圆角与柔和浮起投影。
            if (OperatingSystem.IsWindows())
            {
                window.WindowDecorations = WindowDecorations.BorderOnly;
                window.ExtendClientAreaToDecorationsHint = true;
                Win32Properties.SetWindowCornerPreference(window, Win32Properties.WindowCornerPreference.Round);

                var isWin11 = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);
                window.Resources["ModernDialogOuterPadding"] = new Thickness(0);
                window.Resources["ModernDialogCornerRadius"] = new CornerRadius(0);
                window.Resources["ModernDialogBorderThickness"] = isWin11 ? new Thickness(0) : new Thickness(1);
                window.Resources["ModernDialogShadow"] = BoxShadows.Parse("0 0 0 0 #00000000");
            }
            else
            {
                window.Resources["ModernDialogOuterPadding"] = new Thickness(16);
                window.Resources["ModernDialogCornerRadius"] = new CornerRadius(10);
                window.Resources["ModernDialogBorderThickness"] = new Thickness(1);
                window.Resources["ModernDialogShadow"] = BoxShadows.Parse(
                    isDark ? "0 18 42 0 #80000000" : "0 16 36 0 #32000000");
            }

            window.TransparencyLevelHint = PreferredBlurLevels;
            window.Background = Brushes.Transparent;
            window.TransparencyBackgroundFallback = new SolidColorBrush(
                Color.Parse(isDark ? "#FF16161E" : "#FFF6F7FA"));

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
        /// 为独立现代弹窗内容宿主挂接轻盈克制的入场过渡（遵循系统“减少动态效果”设置）。
        /// </summary>
        public static void PlayEntranceMotion(Visual target)
        {
            if (target == null)
                return;

            if (ModernMotion.IsReducedMotion)
            {
                ModernMotion.ResetVisualState(target, opacity: 1.0);
                return;
            }

            var slot = ModernMotion.EnsureTransformSlot(target);
            target.Opacity = 0.0;
            slot.Translate.X = 0.0;
            slot.Translate.Y = 6.0;
            slot.Scale.ScaleX = 0.985;
            slot.Scale.ScaleY = 0.985;

            ModernMotion.AnimateTo(
                target,
                targetOpacity: 1.0,
                targetTranslateY: 0.0,
                targetScale: 1.0,
                duration: ModernMotion.ContentSwapDuration,
                easing: ModernEasingKind.AppleStandard);
        }

        /// <summary>
        /// 根据弹窗图标与消息语义推导现代状态徽标色调（将“更新检查已完成”等完成确认提升为温和的翠绿成功态）。
        /// </summary>
        public static ModernDialogTone ResolveDialogTone(CustomMessageBoxViewModel viewModel)
        {
            if (viewModel == null)
                return ModernDialogTone.None;

            if (viewModel.Icon == DialogIcon.Information)
            {
                var message = viewModel.MessageText ?? string.Empty;
                if (ContainsAny(
                    message,
                    "已完成",
                    "均已安装",
                    "似乎有效",
                    "已创建",
                    "已打包",
                    "已重置",
                    "已清理",
                    "已保存",
                    "成功",
                    "completed",
                    "installed",
                    "seems to be valid",
                    "successfully",
                    "created"))
                {
                    return ModernDialogTone.Success;
                }

                return ModernDialogTone.Information;
            }

            return viewModel.Icon switch
            {
                DialogIcon.Error => ModernDialogTone.Error,
                DialogIcon.Warning => ModernDialogTone.Warning,
                DialogIcon.Question => ModernDialogTone.Question,
                _ => ModernDialogTone.None,
            };
        }

        private static readonly System.Text.RegularExpressions.Regex MnemonicSuffixRegex =
            new(@"\s*\(_[A-Za-z0-9]\)", System.Text.RegularExpressions.RegexOptions.Compiled);

        /// <summary>
        /// 清理传统 Win32 按钮文本中的快捷键助记符（如 "是 (_Y)" -> "是"、"_Cancel" -> "Cancel"），同时保留倒计时后缀。
        /// </summary>
        public static string CleanButtonLabel(string? rawLabel)
        {
            if (string.IsNullOrEmpty(rawLabel))
                return string.Empty;

            var cleaned = MnemonicSuffixRegex.Replace(rawLabel, string.Empty);
            if (cleaned.Contains('_'))
                cleaned = cleaned.Replace("_", string.Empty);

            return cleaned.Trim();
        }

        /// <summary>
        /// 判断现代模式消息框是否应展示“打包日志”快捷操作：
        /// 仅在错误、警告带报告/帮助链接或显式需要排障上下文时展示，避免在“更新检查已完成”等常规提示中造成视觉干扰。
        /// </summary>
        public static bool ShouldShowTroubleshootingAction(CustomMessageBoxViewModel viewModel)
        {
            if (viewModel == null || !viewModel.ShowPackTroubleshooting)
                return false;

            return viewModel.Icon == DialogIcon.Error
                || viewModel.ShowHelpLinks
                || viewModel.ShowDiscordLink
                || viewModel.ShowReportLinks
                || viewModel.ShowNewGitHubIssue
                || viewModel.ShowOfficialLauncher;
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
            // 开启系统毛玻璃时与主界面二级毛玻璃保持相近通透度，确保文字清晰且不显灰闷；
            // 未开启系统模糊时回退为完全不透明深浅色底。
            if (hasBlur)
                return Color.Parse(isDark ? "#D614141C" : "#E6F4F5F8");

            return Color.Parse(isDark ? "#FF16161E" : "#FFF6F7FA");
        }

        private static LinearGradientBrush CreateTopHighlightBrush(bool isDark)
        {
            // 仅在窗口最顶部 1px 呈现微妙的玻璃折射高光线，呼应 FrostedGlassPanel 的物理材质语言
            return isDark
                ? new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(Color.FromArgb(12, 255, 255, 255), 0.0),
                        new GradientStop(Color.FromArgb(42, 255, 255, 255), 0.5),
                        new GradientStop(Color.FromArgb(12, 255, 255, 255), 1.0),
                    },
                }
                : new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(Color.FromArgb(40, 255, 255, 255), 0.0),
                        new GradientStop(Color.FromArgb(140, 255, 255, 255), 0.5),
                        new GradientStop(Color.FromArgb(40, 255, 255, 255), 1.0),
                    },
                };
        }
    }
}
