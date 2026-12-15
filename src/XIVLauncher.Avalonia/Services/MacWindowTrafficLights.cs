using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace XIVLauncher.Avalonia.Services
{
    /// <summary>
    /// 调整 macOS 原生红黄绿窗口按钮的位置，使其在自定义高度的顶栏内居中。
    /// </summary>
    internal static class MacWindowTrafficLights
    {
        private const double TitleBarHeight = 42.0;
        private const double LeftMargin = 12.0;
        private const double HorizontalSpacing = 23.0;

        [StructLayout(LayoutKind.Sequential)]
        private struct CGPoint
        {
            public double X;
            public double Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CGRect
        {
            public double X;
            public double Y;
            public double Width;
            public double Height;
        }

        private const string ObjCLibrary = "/usr/lib/libobjc.A.dylib";

        [DllImport(ObjCLibrary, EntryPoint = "sel_registerName")]
        private static extern IntPtr SelRegisterName([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

        [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
        private static extern IntPtr SendIntPtr(IntPtr receiver, IntPtr selector);

        [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
        private static extern IntPtr SendIntPtrWithNInt(IntPtr receiver, IntPtr selector, nint arg);

        [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
        private static extern CGRect SendRect(IntPtr receiver, IntPtr selector);

        [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
        private static extern void SendVoidWithCGPoint(IntPtr receiver, IntPtr selector, CGPoint arg);

        [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
        private static extern byte SendByte(IntPtr receiver, IntPtr selector);


        [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend_stret")]
        private static extern void SendRectStret(out CGRect result, IntPtr receiver, IntPtr selector);

        private static class Selectors
        {
            public static readonly IntPtr StandardWindowButton = SelRegisterName("standardWindowButton:");
            public static readonly IntPtr Superview = SelRegisterName("superview");
            public static readonly IntPtr Bounds = SelRegisterName("bounds");
            public static readonly IntPtr Frame = SelRegisterName("frame");
            public static readonly IntPtr IsFlipped = SelRegisterName("isFlipped");
            public static readonly IntPtr SetFrameOrigin = SelRegisterName("setFrameOrigin:");
        }

        private static readonly Dictionary<IntPtr, CGRect[]> OriginalFrames = new();

        public static void Apply(IntPtr nsWindow)
        {
            if (!OperatingSystem.IsMacOS() || nsWindow == IntPtr.Zero)
                return;

            for (var index = 0; index < 3; index++)
            {
                var button = SendIntPtrWithNInt(nsWindow, Selectors.StandardWindowButton, index);
                if (button == IntPtr.Zero)
                    continue;

                var frame = GetRect(button, Selectors.Frame);
                if (frame.Width <= 0 || frame.Height <= 0)
                    continue;

                if (!OriginalFrames.TryGetValue(nsWindow, out var originals))
                {
                    originals = new CGRect[3];
                    OriginalFrames[nsWindow] = originals;
                }

                if (originals[index].Width <= 0)
                    originals[index] = frame;

                var superview = SendIntPtr(button, Selectors.Superview);
                if (superview == IntPtr.Zero)
                    continue;

                var superBounds = GetRect(superview, Selectors.Bounds);
                if (superBounds.Height <= 0)
                    continue;

                var isFlipped = SendByte(superview, Selectors.IsFlipped) != 0;
                var centerFromTop = TitleBarHeight / 2.0;
                var y = isFlipped
                    ? centerFromTop - frame.Height / 2.0
                    : superBounds.Height - centerFromTop - frame.Height / 2.0;

                SendVoidWithCGPoint(
                    button,
                    Selectors.SetFrameOrigin,
                    new CGPoint
                    {
                        X = LeftMargin + index * HorizontalSpacing,
                        Y = y,
                    });
            }
        }

        public static void Restore(IntPtr nsWindow)
        {
            if (!OperatingSystem.IsMacOS() || nsWindow == IntPtr.Zero)
                return;

            if (!OriginalFrames.Remove(nsWindow, out var originals))
                return;

            for (var index = 0; index < originals.Length; index++)
            {
                if (originals[index].Width <= 0)
                    continue;

                var button = SendIntPtrWithNInt(nsWindow, Selectors.StandardWindowButton, index);
                if (button == IntPtr.Zero)
                    continue;

                SendVoidWithCGPoint(
                    button,
                    Selectors.SetFrameOrigin,
                    new CGPoint
                    {
                        X = originals[index].X,
                        Y = originals[index].Y,
                    });
            }
        }

        private static CGRect GetRect(IntPtr receiver, IntPtr selector)
        {
            if (RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
                return SendRect(receiver, selector);

            SendRectStret(out var rect, receiver, selector);
            return rect;
        }
    }
}
