#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using XIVLauncher.Accounts.Cred;
using XIVLauncher.Accounts.Cred.CredProviders;
using XIVLauncher.Common.Dalamud;
using XIVLauncher.Common.PlatformAbstractions;
using XIVLauncher.Xaml;

namespace XIVLauncher.Services
{
    public sealed record InterferingProcessInfo(int ProcessId, string AppName, string? ModuleName, string? WindowTitle);

    public interface IPlatformService
    {
        IWeGameLoginService? WeGameLogin { get; }

        IGameRuntime? GameRuntime { get; }

        ISteam? CreateSteam();

        IDalamudRunner CreateDalamudRunner();

        IGameRunner CreateGameRunner(DalamudLauncher dalamudLauncher, bool dalamudOk, DirectoryInfo dalamudRuntime);

        IDalamudCompatibilityCheck? CreateDalamudCompatibilityCheck();

        CredType GetCredentialType(CredType? configured);

        ICredProvider? CreateCredProvider(CredType credType, CredData credData);

        string? TryDetectGamePath();

        IReadOnlyList<InterferingProcessInfo> GetInterferingProcesses(IEnumerable<FileInfo> files);

        void RunProblemCheck(IDialogService? dialogService = null, IAppLifetime? appLifetime = null);

        string GetOsReleaseInfo();

        void BringProcessMainWindowToFront(int pid);

        void RestoreWindowPlacement(IntPtr hwnd, PreserveWindowPosition.WindowPlacement? savedPlacement);

        PreserveWindowPosition.WindowPlacement? SaveWindowPlacement(IntPtr hwnd);

        void PlaySystemSound(DialogIcon icon);

        void HideWindowFromTaskSwitcher(IntPtr hwnd);

        bool IsShiftKeyPressed();

        bool IsControlKeyPressed();
    }

    public class DefaultPlatformService : IPlatformService
    {
        public virtual IWeGameLoginService? WeGameLogin => null;

        public virtual IGameRuntime? GameRuntime => null;

        public virtual ISteam? CreateSteam() => null;

        public virtual IDalamudRunner CreateDalamudRunner()
            => throw new PlatformNotSupportedException("No IDalamudRunner registered for the current platform.");

        public virtual IGameRunner CreateGameRunner(DalamudLauncher dalamudLauncher, bool dalamudOk, DirectoryInfo dalamudRuntime)
            => throw new PlatformNotSupportedException("No IGameRunner registered for the current platform.");

        public virtual IDalamudCompatibilityCheck? CreateDalamudCompatibilityCheck() => null;

        public virtual CredType GetCredentialType(CredType? configured) => configured ?? CredType.WindowsCredManager;

        public virtual ICredProvider? CreateCredProvider(CredType credType, CredData credData) => null;

        public virtual string? TryDetectGamePath() => null;

        public virtual IReadOnlyList<InterferingProcessInfo> GetInterferingProcesses(IEnumerable<FileInfo> files)
            => Array.Empty<InterferingProcessInfo>();

        public virtual void RunProblemCheck(IDialogService? dialogService = null, IAppLifetime? appLifetime = null)
        {
        }

        public virtual string GetOsReleaseInfo() => Environment.OSVersion.ToString();

        public virtual void BringProcessMainWindowToFront(int pid)
        {
        }

        public virtual void RestoreWindowPlacement(IntPtr hwnd, PreserveWindowPosition.WindowPlacement? savedPlacement)
        {
        }

        public virtual PreserveWindowPosition.WindowPlacement? SaveWindowPlacement(IntPtr hwnd) => null;

        public virtual void PlaySystemSound(DialogIcon icon)
        {
        }

        public virtual void HideWindowFromTaskSwitcher(IntPtr hwnd)
        {
        }

        public virtual bool IsShiftKeyPressed() => false;

        public virtual bool IsControlKeyPressed() => false;
    }

    public sealed class NullShortcutService : IShortcutService
    {
        public void CreateDesktopShortcut(
            string shortcutName,
            string targetPath,
            string? arguments = null,
            string? description = null,
            string? iconPath = null,
            string? workingDirectory = null)
        {
        }

        public string? GetShortcutTarget(string shortcutPath) => null;
    }
}
