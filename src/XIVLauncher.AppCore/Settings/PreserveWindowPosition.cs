using System;
using System.Runtime.InteropServices;

namespace XIVLauncher.Xaml;

public static class PreserveWindowPosition
{
    [Serializable]
    [StructLayout(LayoutKind.Sequential)]
    public struct Point
    {
        public int X;
        public int Y;

        public Point(int x, int y)
        {
            X = x;
            Y = y;
        }
    }

    [Serializable]
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public Rect(int left, int top, int right, int bottom)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
        }
    }

    [Serializable]
    [StructLayout(LayoutKind.Sequential)]
    public struct WindowPlacement
    {
        public int length;
        public int flags;
        public int showCmd;
        public Point minPosition;
        public Point maxPosition;
        public Rect normalPosition;
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPlacement(IntPtr hWnd, [In] ref WindowPlacement lpwndpl);

    [DllImport("user32.dll")]
    private static extern bool GetWindowPlacement(IntPtr hWnd, out WindowPlacement lpwndpl);

    private const int SW_SHOWNORMAL = 1;
    private const int SW_SHOWMINIMIZED = 2;

    public static void RestorePosition(IntPtr hwnd, WindowPlacement? savedPlacement)
    {
        if (savedPlacement == null || hwnd == IntPtr.Zero)
            return;

        var placement = savedPlacement.Value;
        placement.length = Marshal.SizeOf(typeof(WindowPlacement));
        placement.flags = 0;
        placement.showCmd = (placement.showCmd == SW_SHOWMINIMIZED ? SW_SHOWNORMAL : placement.showCmd);

        SetWindowPlacement(hwnd, ref placement);
    }

    public static WindowPlacement SaveWindowPosition(IntPtr hwnd)
    {
        GetWindowPlacement(hwnd, out var wp);
        return wp;
    }
}
