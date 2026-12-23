#nullable enable

using System;
using System.Linq;
using Avalonia;
using Velopack;

namespace XIVLauncher.Avalonia
{
    internal static class Program
    {
        private static bool _forceSoftwareRendering;

        [STAThread]
        public static void Main(string[] args)
        {
            // Handle Velopack install and update hooks before Avalonia creates any windows.
            // Unix packages share a cache across channels. Only apply an update selected from our feed.
            VelopackApp.Build().SetAutoApplyOnStartup(OperatingSystem.IsWindows() && Updates.Enabled).Run();
            _forceSoftwareRendering = ShouldUseSoftwareRendering(args);

            BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(args);
        }

        public static AppBuilder BuildAvaloniaApp()
        {
            var win32Options = new Win32PlatformOptions();

            if (_forceSoftwareRendering)
            {
                win32Options.RenderingMode = new[] { Win32RenderingMode.Software };
            }

            return AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .WithInterFont()
                .With(win32Options)
                .LogToTrace();
        }

        private static bool ShouldUseSoftwareRendering(string[] args)
        {
            if (args.Any(a => string.Equals(a, "--software-render", StringComparison.OrdinalIgnoreCase)))
                return true;

            var swRender = Environment.GetEnvironmentVariable("XL_SWRENDER");
            if (bool.TryParse(swRender, out var useSw) && useSw)
                return true;

            var hwRender = Environment.GetEnvironmentVariable("XL_HWRENDER");
            if (!string.IsNullOrEmpty(hwRender) && bool.TryParse(hwRender, out var useHw) && !useHw)
                return true;

            return false;
        }
    }
}
