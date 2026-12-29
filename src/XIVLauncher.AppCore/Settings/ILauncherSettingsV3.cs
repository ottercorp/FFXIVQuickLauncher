using System;
using System.Collections.Generic;
using System.IO;
using XIVLauncher.Accounts.Cred;
using XIVLauncher.Common;
using XIVLauncher.Common.Addon;
using XIVLauncher.Common.Dalamud;
using XIVLauncher.Common.Game;
using XIVLauncher.Common.Game.Patch.Acquisition;
using XIVLauncher.Xaml;

namespace XIVLauncher.Settings
{
    public interface ILauncherSettingsV3
    {
        #region Launcher Setting

        DirectoryInfo GamePath { get; set; }
        string CompatibilityToolPath { get; set; }
        bool AutologinEnabled { get; set; }
        List<AddonEntry> AddonList { get; set; }
        bool UniqueIdCacheEnabled { get; set; }
        string AdditionalLaunchArgs { get; set; }
        bool InGameAddonEnabled { get; set; }
        DalamudLoadMethod? InGameAddonLoadMethod { get; set; }
        bool OtpServerEnabled { get; set; }
        ClientLanguage? Language { get; set; }
        LauncherLanguage? LauncherLanguage { get; set; }
        string CurrentAccountId { get; set; }
        bool? EncryptArguments { get; set; }
        bool? EncryptArgumentsV2 { get; set; }
        DirectoryInfo PatchPath { get; set; }
        bool? AskBeforePatchInstall { get; set; }
        long SpeedLimitBytes { get; set; }
        decimal DalamudInjectionDelayMs { get; set; }
        bool? KeepPatches { get; set; }
        bool? HasComplainedAboutAdmin { get; set; }
        bool? HasComplainedAboutGShadeDxgi { get; set; }
        bool? HasComplainedAboutNoOtp { get; set; }
        string LastVersion { get; set; }
        AcquisitionMethod? PatchAcquisitionMethod { get; set; }
        bool? HasShownAutoLaunchDisclaimer { get; set; }
        string AcceptLanguage { get; set; }
        DpiAwareness? DpiAwareness { get; set; }
        int? VersionUpgradeLevel { get; set; }
        bool? TreatNonZeroExitCodeAsFailure { get; set; }
        bool? ExitLauncherAfterGameExit { get; set; }
        bool? IsFt { get; set; }
        string DalamudRolloutBucket { get; set; }
        bool? AutoStartSteam { get; set; }
        bool? ForceNorthAmerica { get; set; }

        PreserveWindowPosition.WindowPlacement? MainWindowPlacement { get; set; }
        LoginType? SelectedLoginType { get; set; }
        int? SelectedServer { get; set; }
        bool FastLogin { get; set; }
        bool EnableInjector { get; set; }
        string UpdateChannel { get; set; }
        bool? EnableBeta { get; set; }
        bool? HasAgreeWeGameUsage { get; set; }
        bool? ShowWeGameTokenLogin { get; set; }
        string WeGameLauncherPath { get; set; }
        CredType? CredType { get; set; }

        bool? EnableVerboseLog { get; set; }

        // WeGame 登录是否复用/保存换出的 SID(LoginBySid); 入口统一为 WeGameToken，
        // 自动登录靠这个持久化值决定走 SID 还是 token。
        bool? UseWeGameSid { get; set; }

        /// <summary>
        /// 界面风格：传统或现代。
        /// </summary>
        LauncherUiStyle? UiStyle { get; set; }

        /// <summary>
        /// 现代界面风格的明暗主题模式。
        /// </summary>
        ModernThemeMode? ModernThemeMode { get; set; }

        /// <summary>
        /// 现代界面风格的品牌强调色（#RRGGBB）。
        /// </summary>
        string? ModernAccentColor { get; set; }

        /// <summary>
        /// 现代界面风格选中的壁纸编号（1~12）。
        /// </summary>
        int? ModernWallpaperIndex { get; set; }

        /// <summary>
        /// 现代界面上次正常状态下的窗口宽度和高度（Avalonia 逻辑像素）。
        /// </summary>
        int? ModernWindowWidth { get; set; }
        int? ModernWindowHeight { get; set; }

        /// <summary>
        /// 现代界面通知条与新闻列表是否展开为新闻列表（重启后保持上次状态）。
        /// </summary>
        bool? ModernNoticeListExpanded { get; set; }

        /// <summary>
        /// 现代界面通知条与新闻列表停靠的主页角落（重启后保持上次选择）。
        /// </summary>
        ModernNoticePosition? ModernNoticePosition { get; set; }

        /// <summary>
        /// 现代界面风格自定义壁纸图片路径（旧版单选兼容字段，为空时使用内置官方壁纸）。
        /// </summary>
        string ModernCustomWallpaperPath { get; set; }

        /// <summary>
        /// 现代界面风格已添加的自定义壁纸图片路径列表（最多 4 张）。
        /// </summary>
        List<string>? ModernCustomWallpaperPaths { get; set; }

        /// <summary>
        /// 现代界面风格已选中的背景壁纸标识列表（支持多选，重启时随机展示其中一张）。
        /// </summary>
        List<string>? ModernSelectedWallpapers { get; set; }

        /// <summary>
        /// 现代模式下是否在下次启动时自动登录并直接进入最终大厅阶段。
        /// </summary>
        bool? ModernAutoSignIn { get; set; }

        /// <summary>
        /// macOS DXMT：是否启用 MetalFX 空间超分（DXMT_METALFX_SPATIAL_SWAPCHAIN）。
        /// </summary>
        bool? MacMetalFxSpatialEnabled { get; set; }

        /// <summary>
        /// macOS DXMT：MetalFX 空间超分倍率（d3d11.metalSpatialUpscaleFactor）。
        /// </summary>
        double? MacMetalFxSpatialUpscaleFactor { get; set; }

        /// <summary>
        /// macOS DXMT：帧率上限（d3d11.preferredMaxFrameRate，0 表示不限制）。
        /// </summary>
        int? MacDxmtMaxFrameRate { get; set; }
        string UnixEnvironment { get; set; }
        string UnixWineDebug { get; set; }
        bool? MacMSync { get; set; }
        bool? MacMetalHud { get; set; }
        bool? MacRetinaMode { get; set; }

        /// <summary>
        /// 自定义英文字体名称（为空或未找到字体资源时回退至默认字体）。
        /// </summary>
        string CustomEnglishFont { get; set; }

        /// <summary>
        /// 自定义中文字体名称（为空或未找到字体资源时回退至默认字体）。
        /// </summary>
        string CustomChineseFont { get; set; }

        /// <summary>
        /// 开启批量写入作用域，在作用域结束时合并执行一次磁盘持久化，避免连续修改多项配置时反复阻塞写盘。
        /// </summary>
        IDisposable BeginBatchUpdate() => NoOpSettingsBatchScope.Instance;
        #endregion
    }

    internal sealed class NoOpSettingsBatchScope : IDisposable
    {
        public static readonly NoOpSettingsBatchScope Instance = new();
        public void Dispose() { }
    }
}
