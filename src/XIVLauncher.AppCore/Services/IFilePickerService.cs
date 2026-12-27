#nullable enable

using System.Collections.Generic;
using System.Threading.Tasks;

namespace XIVLauncher.Services
{
    public sealed class FilePickerFilter
    {
        public string DisplayName { get; }
        public string Extensions { get; }

        public FilePickerFilter(string displayName, string extensions)
        {
            DisplayName = displayName;
            Extensions = extensions;
        }
    }

    public sealed class FilePickerOptions
    {
        public string? Title { get; set; }
        public string? InitialDirectory { get; set; }
        public bool EnsurePathExists { get; set; } = true;
        public IReadOnlyList<FilePickerFilter>? Filters { get; set; }
    }

    public sealed class FolderPickerOptions
    {
        public string? Title { get; set; }
        public string? InitialDirectory { get; set; }
        public bool EnsurePathExists { get; set; } = true;
    }

    public interface IFilePickerService
    {
        string? PickFile(FilePickerOptions? options = null);
        Task<string?> PickFileAsync(FilePickerOptions? options = null);
        Task<IReadOnlyList<string>> PickFilesAsync(FilePickerOptions? options = null);
        string? PickFolder(FolderPickerOptions? options = null);
        Task<string?> PickFolderAsync(FolderPickerOptions? options = null);
    }
}
