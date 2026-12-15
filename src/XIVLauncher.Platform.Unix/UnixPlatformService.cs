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

    public override bool IsShiftKeyPressed()
    {
        // Startup precedes the first window's keyboard events.
        if (OperatingSystem.IsMacOS())
        {
            const ulong shiftFlag = 1UL << 17;
            return (CGEventSourceFlagsState(0) & shiftFlag) != 0;
        }

        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            return false;

        var display = XOpenDisplay(0);
        if (display == 0)
            return false;

        try
        {
            const uint shiftMask = 1;
            XQueryPointer(display, XDefaultRootWindow(display), out _, out _, out _, out _, out _, out _, out var mask);
            return (mask & shiftMask) != 0;
        }
        finally
        {
            XCloseDisplay(display);
        }
    }

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static extern ulong CGEventSourceFlagsState(int stateId);

    [DllImport("libX11.so.6")]
    private static extern nint XOpenDisplay(nint displayName);

    [DllImport("libX11.so.6")]
    private static extern nuint XDefaultRootWindow(nint display);

    [DllImport("libX11.so.6")]
    private static extern int XQueryPointer(nint display, nuint window, out nuint root, out nuint child,
        out int rootX, out int rootY, out int winX, out int winY, out uint mask);

    [DllImport("libX11.so.6")]
    private static extern int XCloseDisplay(nint display);

    public override string TryDetectGamePath()
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Games", "FFXIVCN");

    public override CredType GetCredentialType(CredType? configured)
        => configured == CredType.NoEncryption ? CredType.NoEncryption : CredType.LocalKey;

    public override ICredProvider? CreateCredProvider(CredType credType, CredData credData)
        => credType == CredType.LocalKey ? new UnixLocalKeyProvider(credData) : null;
}
