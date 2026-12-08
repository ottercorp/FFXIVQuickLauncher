#nullable enable

using System.Threading.Tasks;

namespace XIVLauncher.Services
{
    public interface IClipboardService
    {
        void SetText(string text);
        string? GetText();
        Task SetTextAsync(string text);
        Task<string?> GetTextAsync();
    }
}
