#nullable enable

using System;
using Avalonia.Controls;
using Avalonia.Threading;
using XIVLauncher.Avalonia.Views;
using XIVLauncher.Common.Game;
using XIVLauncher.Services;

namespace XIVLauncher.Avalonia.Services
{
    public class AvaloniaProgressWindowHandle : IProgressWindowHandle
    {
        protected readonly Window Window;
        private volatile bool _isClosed;

        public AvaloniaProgressWindowHandle(Window window)
        {
            Window = window ?? throw new ArgumentNullException(nameof(window));
            Window.Closed += (_, _) => _isClosed = true;
        }

        protected void InvokeOnUiThread(Action action)
        {
            if (_isClosed)
                return;

            void ExecuteIfOpen()
            {
                if (_isClosed)
                    return;

                action();
            }

            if (Dispatcher.UIThread.CheckAccess())
                ExecuteIfOpen();
            else
                Dispatcher.UIThread.Invoke(ExecuteIfOpen);
        }

        public void Show() => InvokeOnUiThread(Window.Show);

        public void Hide() => InvokeOnUiThread(Window.Hide);

        public void Close() => InvokeOnUiThread(Window.Close);

        public void Activate() => InvokeOnUiThread(Window.Activate);
    }

    public sealed class AvaloniaIntegrityCheckProgressHandle : AvaloniaProgressWindowHandle, IIntegrityCheckProgressHandle
    {
        private readonly Action<IntegrityCheck.IntegrityCheckProgress> _updateProgress;

        public AvaloniaIntegrityCheckProgressHandle(IntegrityCheckProgressWindow window)
            : this(window, window.UpdateProgress)
        {
        }

        public AvaloniaIntegrityCheckProgressHandle(Window window, Action<IntegrityCheck.IntegrityCheckProgress> updateProgress)
            : base(window)
        {
            _updateProgress = updateProgress ?? throw new ArgumentNullException(nameof(updateProgress));
        }

        public void UpdateProgress(IntegrityCheck.IntegrityCheckProgress progress)
        {
            InvokeOnUiThread(() => _updateProgress(progress));
        }
    }
}
