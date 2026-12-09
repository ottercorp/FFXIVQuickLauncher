#nullable enable

using System;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace XIVLauncher.Avalonia.Services
{
    /// <summary>
    /// Bridges Avalonia's async UI APIs (ShowDialog, StorageProvider, Clipboard) to synchronous
    /// service contracts without deadlocking the UI thread.
    /// </summary>
    internal static class AvaloniaDispatcherBridge
    {
        public static T RunSyncOnUiThread<T>(Func<Task<T>> asyncFunc)
        {
            if (asyncFunc == null)
                throw new ArgumentNullException(nameof(asyncFunc));

            if (Dispatcher.UIThread.CheckAccess())
            {
                var task = asyncFunc();
                if (task.IsCompleted)
                    return task.GetAwaiter().GetResult();

                var frame = new DispatcherFrame();
                _ = task.ContinueWith(
                    _ =>
                    {
                        frame.Continue = false;
                        Dispatcher.UIThread.Post(() => frame.Continue = false);
                    },
                    TaskScheduler.Default);

                if (!task.IsCompleted)
                    Dispatcher.UIThread.PushFrame(frame);

                return task.GetAwaiter().GetResult();
            }

            return Dispatcher.UIThread.InvokeAsync(asyncFunc).GetAwaiter().GetResult();
        }

        public static void RunSyncOnUiThread(Func<Task> asyncAction)
        {
            if (asyncAction == null)
                throw new ArgumentNullException(nameof(asyncAction));

            RunSyncOnUiThread<object?>(async () =>
            {
                await asyncAction().ConfigureAwait(true);
                return null;
            });
        }
    }
}
