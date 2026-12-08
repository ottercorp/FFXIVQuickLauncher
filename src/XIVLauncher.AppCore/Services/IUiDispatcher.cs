#nullable enable

using System;
using System.Threading.Tasks;

namespace XIVLauncher.Services
{
    public interface IUiDispatcher
    {
        bool CheckAccess();
        void Invoke(Action action);
        T Invoke<T>(Func<T> func);
        Task InvokeAsync(Action action);
        Task<T> InvokeAsync<T>(Func<T> func);
        Task InvokeAsync(Func<Task> asyncAction);
        Task<T> InvokeAsync<T>(Func<Task<T>> asyncFunc);
        void Post(Action action);
    }
}
