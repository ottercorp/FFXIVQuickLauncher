#nullable enable

using System;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Serilog;

namespace XIVLauncher.Avalonia.Services
{
    /// <summary>
    /// Windows 11 中文输入法（TSF / 微软拼音）兼容性修复：
    /// Avalonia 的 Imm32InputMethod 在输入框失焦后会调用 ImmAssociateContext(hwnd, 0) 解除窗口默认输入法上下文，
    /// 下次输入框重新获焦时若 ImmGetContext 返回 0，Avalonia 会调用 ImmCreateContext() 分配全新的非默认上下文，
    /// 在 Windows 11 微软拼音下会导致第二次聚焦输入框后无法输入汉字（且每次失焦/获焦泄漏一个 HIMC）。
    /// 在 TextBox 获焦阶段（早于 TextInputMethodManager 调度 EnableImm）先通过 IACE_DEFAULT 恢复窗口原始默认 HIMC，
    /// 即可让 Avalonia 复用系统默认输入法上下文，彻底避免微软拼音失效。
    /// </summary>
    internal static class Win32ImeHelper
    {
        private const uint IaceDefault = 0x0010;
        private static bool _isRegistered;

        public static void RegisterGlobalTextBoxFix()
        {
            if (!OperatingSystem.IsWindows() || _isRegistered)
                return;

            _isRegistered = true;
            InputElement.GotFocusEvent.AddClassHandler<TextBox>(OnTextBoxGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
        }

        private static void OnTextBoxGotFocus(TextBox textBox, FocusChangedEventArgs e)
        {
            // 排除只读框、密码框与显式禁用 IME 的输入框，避免登录密码框意外唤出中文输入法
            if (textBox.IsReadOnly || textBox.PasswordChar != '\0' || !InputMethod.GetIsInputMethodEnabled(textBox))
                return;

            EnsureDefaultInputContext(textBox);
        }

        public static void EnsureDefaultInputContext(Control control)
        {
            if (!OperatingSystem.IsWindows())
                return;

            try
            {
                var hwnd = TopLevel.GetTopLevel(control)?.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
                if (hwnd == IntPtr.Zero)
                    return;

                var existingHimc = ImmGetContext(hwnd);
                if (existingHimc != IntPtr.Zero)
                {
                    ImmReleaseContext(hwnd, existingHimc);
                    return;
                }

                // 窗口当前已无关联 HIMC（通常被 Avalonia 的 DisableImm 解除），恢复系统默认 HIMC
                ImmAssociateContextEx(hwnd, IntPtr.Zero, IaceDefault);
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "恢复 Windows 默认输入法上下文时发生异常");
            }
        }

        [DllImport("imm32.dll", ExactSpelling = true)]
        private static extern IntPtr ImmGetContext(IntPtr hWnd);

        [DllImport("imm32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ImmReleaseContext(IntPtr hWnd, IntPtr hIMC);

        [DllImport("imm32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ImmAssociateContextEx(IntPtr hWnd, IntPtr hIMC, uint dwFlags);
    }
}
