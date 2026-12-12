#nullable enable
using System;
using System.IO;
using System.Runtime.InteropServices;
using XIVLauncher.Accounts.Cred;
using XIVLauncher.Common;
using XIVLauncher.Common.Dalamud;
using XIVLauncher.Common.PlatformAbstractions;
using XIVLauncher.Common.Unix;
using XIVLauncher.Common.Unix.Compatibility;
using XIVLauncher.Services;

namespace XIVLauncher.Platform.Unix;

public sealed class UnixPlatformService(UnixGameRuntime runtime) : DefaultPlatformService
{
    public override IGameRuntime GameRuntime => runtime;

    public override ISteam CreateSteam() => new UnixSteam();

    public override IDalamudRunner CreateDalamudRunner()
        => new UnixDalamudRunner(runtime, new DirectoryInfo(Path.Combine(Paths.RoamingPath, "runtime")));

    public override IDalamudCompatibilityCheck CreateDalamudCompatibilityCheck() => new UnixDalamudCompatibilityCheck();

    public override IGameRunner CreateGameRunner(DalamudLauncher dalamudLauncher, bool dalamudOk, DirectoryInfo dalamudRuntime)
        => new UnixGameRunner(runtime, dalamudLauncher, dalamudOk);

    public override string GetOsReleaseInfo() => RuntimeInformation.OSDescription;

    public override string TryDetectGamePath()
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Games", "FFXIVCN");

    public override CredType GetCredentialType(CredType? configured)
        => configured == CredType.NoEncryption ? CredType.NoEncryption : CredType.LocalKey;

    public override ICredProvider? CreateCredProvider(CredType credType, CredData credData)
        => credType == CredType.LocalKey ? new UnixLocalKeyProvider(credData) : null;
}
