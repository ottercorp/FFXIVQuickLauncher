#nullable enable

using System;
using System.Diagnostics;
using System.Windows;
using Serilog;

namespace XIVLauncher.Services.Wpf
{
    public sealed class WpfAppLifetime : IAppLifetime
    {
        private readonly IUiDispatcher _dispatcher;

        public WpfAppLifetime(IUiDispatcher dispatcher)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        }

        public void Exit(int exitCode = 0)
        {
            Log.CloseAndFlush();
            Environment.Exit(exitCode);
        }

        public void Shutdown()
        {
            if (Application.Current == null)
            {
                Exit(0);
                return;
            }

            _dispatcher.Invoke(() => Application.Current.Shutdown());
        }

        public void RestartElevated(string? arguments = null)
        {
            var executablePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrEmpty(executablePath))
                throw new InvalidOperationException("Could not determine the current executable path.");

            var startInfo = new ProcessStartInfo
            {
                FileName = executablePath,
                Arguments = arguments ?? string.Empty,
                UseShellExecute = true,
                Verb = "runas",
            };

            Process.Start(startInfo);
            Exit(0);
        }
    }
}
