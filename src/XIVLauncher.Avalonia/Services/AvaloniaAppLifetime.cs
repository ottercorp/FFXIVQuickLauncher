#nullable enable

using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Serilog;
using XIVLauncher.Services;

namespace XIVLauncher.Avalonia.Services
{
    public sealed class AvaloniaAppLifetime : IAppLifetime
    {
        private readonly IUiDispatcher _dispatcher;
        private readonly Func<IClassicDesktopStyleApplicationLifetime?> _lifetimeProvider;

        public AvaloniaAppLifetime(
            IUiDispatcher dispatcher,
            Func<IClassicDesktopStyleApplicationLifetime?>? lifetimeProvider = null)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _lifetimeProvider = lifetimeProvider
                ?? (() => Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime);
        }

        public void Exit(int exitCode = 0)
        {
            Log.CloseAndFlush();
            Environment.Exit(exitCode);
        }

        public void Shutdown()
        {
            var lifetime = _lifetimeProvider();
            if (lifetime == null)
            {
                Exit(0);
                return;
            }

            _dispatcher.Invoke(() => lifetime.Shutdown());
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
