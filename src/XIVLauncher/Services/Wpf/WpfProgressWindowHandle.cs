#nullable enable

using System;
using System.Windows;
using XIVLauncher.Common.Game;
using XIVLauncher.Windows;

namespace XIVLauncher.Services.Wpf
{
    public class WpfProgressWindowHandle : IProgressWindowHandle
    {
        protected readonly Window Window;

        public WpfProgressWindowHandle(Window window)
        {
            Window = window ?? throw new ArgumentNullException(nameof(window));
        }

        protected void InvokeOnWindowDispatcher(Action action)
        {
            var dispatcher = Window.Dispatcher;
            if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
                return;

            if (dispatcher.CheckAccess())
                action();
            else
                dispatcher.Invoke(action);
        }

        public void Show() => InvokeOnWindowDispatcher(Window.Show);

        public void Hide() => InvokeOnWindowDispatcher(Window.Hide);

        public void Close() => InvokeOnWindowDispatcher(Window.Close);

        public void Activate() => InvokeOnWindowDispatcher(() => Window.Activate());
    }

    public sealed class WpfIntegrityCheckProgressHandle : WpfProgressWindowHandle, IIntegrityCheckProgressHandle
    {
        private readonly IntegrityCheckProgressWindow _integrityWindow;

        public WpfIntegrityCheckProgressHandle(IntegrityCheckProgressWindow window)
            : base(window)
        {
            _integrityWindow = window;
        }

        public void UpdateProgress(IntegrityCheck.IntegrityCheckProgress progress)
        {
            InvokeOnWindowDispatcher(() => _integrityWindow.UpdateProgress(progress));
        }
    }
}
