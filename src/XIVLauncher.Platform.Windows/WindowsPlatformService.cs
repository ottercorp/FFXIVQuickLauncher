#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Serilog;
using XIVLauncher.Accounts.Cred;
using XIVLauncher.Accounts.Cred.CredProviders;
using XIVLauncher.Common;
using XIVLauncher.Common.Dalamud;
using XIVLauncher.Common.Game;
using XIVLauncher.Common.PlatformAbstractions;
using XIVLauncher.Common.Util;
using XIVLauncher.Common.Windows;
using XIVLauncher.Platform.Windows.CredProviders;
using XIVLauncher.Services;
using XIVLauncher.Xaml;

namespace XIVLauncher.Platform.Windows;

public sealed partial class WindowsPlatformService : IPlatformService
{
    private const int SW_RESTORE = 9;
    private const int SW_SHOWNORMAL = 1;
    private const int SW_SHOWMINIMIZED = 2;
    private const int SW_SHOWMAXIMIZED = 3;
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;

    public IWeGameLoginService WeGameLogin { get; } = new WeGame.WindowsWeGameLoginService();

    public IGameRuntime? GameRuntime => null;

    public CredType GetCredentialType(CredType? configured)
        => configured is null or CredType.LocalKey ? CredType.WindowsCredManager : configured.Value;

    public ISteam? CreateSteam() => new WindowsSteam();

    public IDalamudRunner CreateDalamudRunner() => new WindowsDalamudRunner();

    public IGameRunner CreateGameRunner(DalamudLauncher dalamudLauncher, bool dalamudOk, DirectoryInfo dalamudRuntime)
        => new WindowsGameRunner(dalamudLauncher, dalamudOk, dalamudRuntime);

    public IDalamudCompatibilityCheck? CreateDalamudCompatibilityCheck() => new WindowsDalamudCompatibilityCheck();

    public ICredProvider? CreateCredProvider(CredType credType, CredData credData) => credType switch
    {
        CredType.WindowsCredManager => new CredentialManager(credData),
        CredType.WindowsHello => new WindowsHello(credData),
        _ => null,
    };

    public string? TryDetectGamePath()
    {
        var foundVersions = new Dictionary<string, SeVersion>();

        foreach (var registryView in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, registryView);

            using (var subkey = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{2B41E132-07DF-4925-A3D3-F2D1765CCDFE}"))
            {
                if (subkey?.GetValue("DisplayIcon", null) is string displayIcon)
                {
                    var path = Directory.GetParent(displayIcon)?.FullName;
                    if (path is { Length: > 0 } && Directory.Exists(path) && GameHelpers.IsValidGamePath(path) && !foundVersions.ContainsKey(path))
                    {
                        var baseVersion = Repository.Ffxiv.GetVer(new DirectoryInfo(path));
                        foundVersions.Add(path, SeVersion.Parse(baseVersion));
                    }
                }
            }

            using (var subkey = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\最终幻想14"))
            {
                if (subkey?.GetValue("InstallLocation", null) is string path)
                {
                    if (path is { Length: > 0 } && Directory.Exists(path) && GameHelpers.IsValidGamePath(path) && !foundVersions.ContainsKey(path))
                    {
                        var baseVersion = Repository.Ffxiv.GetVer(new DirectoryInfo(path));
                        foundVersions.Add(path, SeVersion.Parse(baseVersion));
                    }
                }
            }
        }

        return foundVersions.Count == 0 ? null : foundVersions.OrderByDescending(x => x.Value).First().Key;
    }

    public IReadOnlyList<InterferingProcessInfo> GetInterferingProcesses(IEnumerable<FileInfo> files)
    {
        using var restartManager = new WindowsRestartManager();
        restartManager.Register(files: files);
        var programs = restartManager.GetInterferingProcesses(out _);

        return programs.Select(x =>
        {
            var process = x.Process;
            return new InterferingProcessInfo(
                x.UniqueProcess.dwProcessId,
                x.AppName,
                process?.MainModule?.ModuleName,
                process?.MainWindowTitle);
        }).ToList();
    }

    public void RunProblemCheck(IDialogService? dialogService = null, IAppLifetime? appLifetime = null)
        => WindowsProblemCheck.RunCheck(dialogService, appLifetime);

    public string GetOsReleaseInfo()
    {
        var releaseId = "???";
        try
        {
            releaseId = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion",
                "ReleaseId", string.Empty)?.ToString() ?? string.Empty;
        }
        catch
        {
            // ignored
        }

        return $"{Environment.OSVersion} - {releaseId} ({Environment.Version})";
    }

    public void BringProcessMainWindowToFront(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            var hWnd = process.MainWindowHandle;
            if (hWnd != IntPtr.Zero)
            {
                _ = ShowWindow(hWnd, SW_RESTORE);
                _ = SetForegroundWindow(hWnd);
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Fail to bring {pid} to front,{ex}");
        }
    }

    public unsafe void RestoreWindowPlacement(IntPtr hwnd, PreserveWindowPosition.WindowPlacement? savedPlacement)
    {
        if (savedPlacement == null || hwnd == IntPtr.Zero)
            return;

        var placement = savedPlacement.Value;
        if (placement.normalPosition.Right <= placement.normalPosition.Left ||
            placement.normalPosition.Bottom <= placement.normalPosition.Top)
        {
            return;
        }

        placement.length = Marshal.SizeOf<PreserveWindowPosition.WindowPlacement>();
        placement.flags = 0;
        placement.showCmd = placement.showCmd == SW_SHOWMAXIMIZED ? SW_SHOWMAXIMIZED : SW_SHOWNORMAL;

        _ = SetWindowPlacement(hwnd, &placement);
    }

    public unsafe PreserveWindowPosition.WindowPlacement? SaveWindowPlacement(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return null;

        PreserveWindowPosition.WindowPlacement wp = default;
        wp.length = Marshal.SizeOf<PreserveWindowPosition.WindowPlacement>();
        if (!GetWindowPlacement(hwnd, &wp))
            return null;

        if (wp.normalPosition.Right <= wp.normalPosition.Left ||
            wp.normalPosition.Bottom <= wp.normalPosition.Top)
        {
            return null;
        }

        return wp;
    }

    public void PlaySystemSound(DialogIcon icon)
    {
        if (icon == DialogIcon.None)
            return;

        var soundType = icon switch
        {
            DialogIcon.Error => 0x00000010u,
            DialogIcon.Question => 0x00000020u,
            DialogIcon.Warning => 0x00000030u,
            DialogIcon.Information => 0x00000040u,
            _ => 0x00000000u,
        };

        _ = MessageBeep(soundType);
    }

    public void HideWindowFromTaskSwitcher(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return;

        var exStyle = GetWindowLongAuto(hwnd, GWL_EXSTYLE).ToInt64();
        exStyle |= WS_EX_TOOLWINDOW;
        _ = SetWindowLongAuto(hwnd, GWL_EXSTYLE, new IntPtr(exStyle));
    }

    public bool IsShiftKeyPressed() => (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;

    public bool IsControlKeyPressed() => (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;

    private static IntPtr GetWindowLongAuto(IntPtr hwnd, int index)
        => IntPtr.Size == 4 ? new IntPtr(GetWindowLong32(hwnd, index)) : GetWindowLongPtr64(hwnd, index);

    private static IntPtr SetWindowLongAuto(IntPtr hwnd, int index, IntPtr value)
        => IntPtr.Size == 4 ? new IntPtr(SetWindowLong32(hwnd, index, value.ToInt32())) : SetWindowLongPtr64(hwnd, index, value);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetWindowPlacement(IntPtr hWnd, PreserveWindowPosition.WindowPlacement* lpwndpl);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetWindowPlacement(IntPtr hWnd, PreserveWindowPosition.WindowPlacement* lpwndpl);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MessageBeep(uint uType);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int vKey);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong32(IntPtr hWnd, int nIndex);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static partial int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
}
