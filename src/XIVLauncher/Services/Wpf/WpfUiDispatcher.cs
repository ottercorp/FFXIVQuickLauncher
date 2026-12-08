#nullable enable

using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace XIVLauncher.Services.Wpf
{
    public sealed class WpfUiDispatcher : IUiDispatcher
    {
        private readonly Func<Dispatcher> _dispatcherProvider;

        public WpfUiDispatcher(Func<Dispatcher>? dispatcherProvider = null)
        {
            _dispatcherProvider = dispatcherProvider ?? (() => Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher);
        }

        private Dispatcher Dispatcher => _dispatcherProvider();

        public bool CheckAccess() => Dispatcher.CheckAccess();

        public void Invoke(Action action)
        {
            var dispatcher = Dispatcher;
            if (dispatcher.CheckAccess())
                action();
            else
                dispatcher.Invoke(action);
        }

        public T Invoke<T>(Func<T> func)
        {
            var dispatcher = Dispatcher;
            return dispatcher.CheckAccess() ? func() : dispatcher.Invoke(func);
        }

        public Task InvokeAsync(Action action)
        {
            return Dispatcher.InvokeAsync(action).Task;
        }

        public Task<T> InvokeAsync<T>(Func<T> func)
        {
            return Dispatcher.InvokeAsync(func).Task;
        }

        public Task InvokeAsync(Func<Task> asyncAction)
        {
            return Dispatcher.InvokeAsync(asyncAction).Task.Unwrap();
        }

        public Task<T> InvokeAsync<T>(Func<Task<T>> asyncFunc)
        {
            return Dispatcher.InvokeAsync(asyncFunc).Task.Unwrap();
        }

        public void Post(Action action)
        {
            Dispatcher.BeginInvoke(action);
        }
    }
}
