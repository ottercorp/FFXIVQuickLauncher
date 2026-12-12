#nullable enable
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace XIVLauncher.Common.PlatformAbstractions;

/// <summary>A compatibility runtime required by the native launcher to start the Windows client.</summary>
public interface IGameRuntime
{
    string PathHint { get; }
    Task PrepareAsync(string? customPath, DirectoryInfo gameDirectory, Action<string> progress, CancellationToken cancellationToken);
}
