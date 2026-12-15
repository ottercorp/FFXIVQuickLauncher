#nullable enable

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using XIVLauncher.Services;
using XIVLauncher.Settings;

namespace XIVLauncher.Platform.Windows.WeGame;

internal sealed class WindowsWeGameLoginService : IWeGameLoginService
{
    public async Task<(string UserId, string Token)?> LoginAsync(ILauncherSettingsV3 settings,
        IFilePickerService picker, IDialogService dialog, IProgress<string> progress, CancellationToken cancellationToken)
    {
        var sdologinDir = await EnsureWeGameLauncherPathAsync(settings, picker, dialog).ConfigureAwait(false);
        if (sdologinDir == null) return null;

        while (true)
        {
            try
            {
                var capturer = new WeGameLoginCapturer();
                return await capturer
                    .CaptureAsync(sdologinDir, cancellationToken, progress)
                    .ConfigureAwait(false);
            }
            catch (VersionDllPermissionDeniedException permEx)
            {
                if (!await TryElevatedCopyAsync(dialog, permEx, cancellationToken).ConfigureAwait(false)) return null;
                // 复制完, 下个 while 循环重试 CaptureAsync
            }
            catch (WeGameCapturePipeBusyException)
            {
                dialog.Show(
                    "命名管道 ApkalluCaller 已被另一个进程占用, 请确认是否同时启动了多个 XIVLauncherCN 后重试。",
                    "WeGame 登录", DialogButtons.OK, DialogIcon.Warning);
                return null;
            }
            catch (Exception ex) when (cancellationToken.IsCancellationRequested)
            {
                Log.Information(ex, "手动取消 WeGame 登录抓取");
                return null;
            }
        }
    }

    private static async Task<string?> EnsureWeGameLauncherPathAsync(ILauncherSettingsV3 settings, IFilePickerService picker, IDialogService dialog)
    {
        var current = settings.WeGameLauncherPath;
        if (WeGamePathValidator.IsValidSdologinDir(current))
            return current;

        var root = await picker.PickFolderAsync(new FolderPickerOptions
        {
            EnsurePathExists = true,
            Title = "请选择 WeGame 版最终幻想 14 安装目录",
        }).ConfigureAwait(false);

        if (string.IsNullOrEmpty(root))
            return null;

        if (!WeGamePathValidator.IsValidGameRoot(root))
        {
            dialog.Show(
                "未识别为 WeGame 版最终幻想 14 安装目录, 请确认所选路径。",
                "WeGame 登录", DialogButtons.OK, DialogIcon.Error);
            return null;
        }

        var sdologinDir = WeGamePathValidator.DeriveSdologinDir(root);
        if (!WeGamePathValidator.IsValidSdologinDir(sdologinDir))
        {
            dialog.Show(
                $"未在 {sdologinDir} 下找到 sdologin.exe, 请确认所选路径完整。",
                "WeGame 登录", DialogButtons.OK, DialogIcon.Error);
            return null;
        }

        settings.WeGameLauncherPath = sdologinDir;
        return sdologinDir;
    }

    private static async Task<bool> TryElevatedCopyAsync(IDialogService dialog, VersionDllPermissionDeniedException ex, CancellationToken cancellationToken)
    {
        var ask = DialogBuilder
            .NewFrom("写入 WeGame 安装目录失败, 需要管理员权限。\n" +
                     "点击\"确定\"后系统会弹出权限确认窗口, 请同意继续。")
            .WithIcon(DialogIcon.Warning)
            .WithButtons(DialogButtons.OKCancel)
            .WithCaption("WeGame 登录")
            .Show(dialog);

        if (ask != DialogResult.OK)
            return false;

        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/C copy /Y \"{ex.Source}\" \"{ex.Destination}\"",
            Verb = "runas",
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            CreateNoWindow = true,
        };

        try
        {
            using var proc = Process.Start(psi);
            if (proc == null)
            {
                dialog.Show("启动复制进程失败。", "WeGame 登录",
                    DialogButtons.OK, DialogIcon.Error);
                return false;
            }

            await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

            if (proc.ExitCode != 0 ||
                !WeGameLoginCapturer.HashEquals(ex.Source, ex.Destination))
            {
                dialog.Show("复制 version.dll 失败, 请稍后再试。",
                    "WeGame 登录", DialogButtons.OK, DialogIcon.Error);
                return false;
            }

            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }
}
