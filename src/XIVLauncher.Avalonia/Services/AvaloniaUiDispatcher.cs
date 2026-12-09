#nullable enable

using System;
using System.Threading.Tasks;
using Avalonia.Threading;
using XIVLauncher.Services;

namespace XIVLauncher.Avalonia.Services
{
    public sealed class AvaloniaUiDispatcher : IUiDispatcher
    {
        public bool CheckAccess() => Dispatcher.UIThread.CheckAccess();

        public void Invoke(Action action)
        {
            if (action == null)
                throw new ArgumentNullException(nameof(action));

            if (CheckAccess())
            {
                action();
                return;
            }

            Dispatcher.UIThread.Invoke(action);
        }

        public T Invoke<T>(Func<T> func)
        {
            if (func == null)
                throw new ArgumentNullException(nameof(func));

            if (CheckAccess())
                return func();

            return Dispatcher.UIThread.Invoke(func);
        }

        public Task InvokeAsync(Action action)
        {
            if (action == null)
                throw new ArgumentNullException(nameof(action));

            if (CheckAccess())
            {
                action();
                return Task.CompletedTask;
            }

            return Dispatcher.UIThread.InvokeAsync(action).GetTask();
        }

        public Task<T> InvokeAsync<T>(Func<T> func)
        {
            if (func == null)
                throw new ArgumentNullException(nameof(func));

            if (CheckAccess())
                return Task.FromResult(func());

            return Dispatcher.UIThread.InvokeAsync(func).GetTask();
        }

        public Task InvokeAsync(Func<Task> asyncAction)
        {
            if (asyncAction == null)
                throw new ArgumentNullException(nameof(asyncAction));

            if (CheckAccess())
                return asyncAction();

            return Dispatcher.UIThread.InvokeAsync(asyncAction);
        }

        public Task<T> InvokeAsync<T>(Func<Task<T>> asyncFunc)
        {
            if (asyncFunc == null)
                throw new ArgumentNullException(nameof(asyncFunc));

            if (CheckAccess())
                return asyncFunc();

            return Dispatcher.UIThread.InvokeAsync(asyncFunc);
        }

        public void Post(Action action)
        {
            if (action == null)
                throw new ArgumentNullException(nameof(action));

            Dispatcher.UIThread.Post(action);
        }
    }
}
