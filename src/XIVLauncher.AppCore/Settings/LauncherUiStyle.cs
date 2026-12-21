namespace XIVLauncher.Settings
{
    /// <summary>
    /// 启动器界面风格。
    /// </summary>
    public enum LauncherUiStyle
    {
        /// <summary>
        /// 传统界面风格（原有主题）。
        /// </summary>
        Classic = 0,

        /// <summary>
        /// 现代界面风格（复刻新版官方启动器主题）。
        /// </summary>
        Modern = 1,
    }

    /// <summary>
    /// 现代界面风格的明暗配色模式。
    /// </summary>
    public enum ModernThemeMode
    {
        /// <summary>
        /// 深色主题。
        /// </summary>
        Dark = 0,

        /// <summary>
        /// 浅色主题。
        /// </summary>
        Light = 1,
    }

    /// <summary>
    /// 现代界面通知条与新闻列表在主页中的停靠角落。
    /// </summary>
    public enum ModernNoticePosition
    {
        TopLeft = 0,
        TopRight = 1,
        BottomLeft = 2,
        BottomRight = 3,
    }
}
