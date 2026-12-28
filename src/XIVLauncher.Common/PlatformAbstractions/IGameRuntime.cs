#nullable enable
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace XIVLauncher.Common.PlatformAbstractions;

public sealed record MacDxmtOptions(
    bool MetalFxSpatialEnabled = false,
    double MetalFxSpatialUpscaleFactor = 2.0,
    int MaxFrameRate = 0,
    bool? RetinaMode = null,
    bool MetalHud = false,
    bool MSync = true);

/// <summary>A compatibility runtime required by the native launcher to start the Windows client.</summary>
public interface IGameRuntime
{
    string PathHint { get; }
    bool IsGameRunningByCommandLine(DirectoryInfo gameDirectory);
    Task PrepareAsync(string? customPath, DirectoryInfo gameDirectory, Action<string> progress, CancellationToken cancellationToken);
    void ConfigureMacDxmt(MacDxmtOptions options) { }
    void ConfigureEnvironment(string? debug, string? variables) { }
}
