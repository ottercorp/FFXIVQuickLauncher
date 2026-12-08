using System.Windows;
using System.Windows.Interop;

namespace XIVLauncher.Xaml;

public static class WpfWindowPosition
{
    public static void RestorePosition(Window window, PreserveWindowPosition.WindowPlacement? savedPlacement)
    {
        if (savedPlacement == null)
            return;

        var hwnd = new WindowInteropHelper(window).Handle;
        PreserveWindowPosition.RestorePosition(hwnd, savedPlacement);
    }

    public static PreserveWindowPosition.WindowPlacement SaveWindowPosition(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        return PreserveWindowPosition.SaveWindowPosition(hwnd);
    }
}
