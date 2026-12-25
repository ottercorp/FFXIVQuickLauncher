#nullable enable

using Avalonia.Controls;

namespace XIVLauncher.Avalonia.Views.Modern
{
    /// <summary>
    /// 现代模式登录后大厅独立的毛玻璃注入器子视图（首次打开注入器页时懒加载）。
    /// </summary>
    public partial class ModernInjectPageView : UserControl
    {
        public ModernInjectPageView()
        {
            InitializeComponent();
        }
    }
}
