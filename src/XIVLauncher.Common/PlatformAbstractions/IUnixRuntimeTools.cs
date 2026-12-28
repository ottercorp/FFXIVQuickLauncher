#nullable enable
using System.IO;
using System.Threading.Tasks;

namespace XIVLauncher.Common.PlatformAbstractions;

public enum WineUtility { Winecfg, Regedit }

public interface IUnixRuntimeTools
{
    string PrefixPath { get; }
    Task RunUtilityAsync(WineUtility utility, string? customPath, DirectoryInfo game);
    Task<bool> WaitForPrefixIdleAsync(string? customPath);
    string BackupPrefix();
    Task ClearShaderCacheAsync();
}
