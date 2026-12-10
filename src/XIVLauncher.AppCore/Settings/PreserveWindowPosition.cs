using System;
using System.Runtime.InteropServices;
using XIVLauncher.Services;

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

    public static void RestorePosition(IntPtr hwnd, WindowPlacement? savedPlacement)
    {
        AppServices.Platform.RestoreWindowPlacement(hwnd, savedPlacement);
    }

    public static WindowPlacement SaveWindowPosition(IntPtr hwnd)
    {
        return AppServices.Platform.SaveWindowPlacement(hwnd) ?? default;
    }
}
