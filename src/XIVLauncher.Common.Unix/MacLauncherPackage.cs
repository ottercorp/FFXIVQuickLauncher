#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace XIVLauncher.Common.Unix;

internal static class MacLauncherPackage
{
    internal static async Task ExtractAsync(string dmg, string installed, string staged, CancellationToken token)
    {
        // Reuse the installed app's designated requirement (bundle identifier and Developer ID team).
        var requirements = await RunAsync(token, "/usr/bin/codesign", "-d", "-r-", installed).ConfigureAwait(false);
        const string prefix = "designated => ";
        var line = requirements.Split('\n').SingleOrDefault(x => x.StartsWith(prefix, StringComparison.Ordinal));
        if (line == null || !line.Contains("certificate leaf[subject.OU]", StringComparison.Ordinal))
            throw new InvalidDataException("当前应用缺少 Developer ID 签名。");

        var mount = Directory.CreateTempSubdirectory("xivlauncher-dmg-").FullName;
        var app = Path.Combine(mount, "XIVLauncherCN.app");
        var attached = false;
        try
        {
            await RunAsync(token, "/usr/bin/hdiutil", "attach", "-readonly", "-nobrowse", "-mountpoint", mount, dmg).ConfigureAwait(false);
            attached = true;
            await RunAsync(token, "/usr/bin/ditto", app, staged).ConfigureAwait(false);
        }
        finally
        {
            // Cancellation can arrive after the volume mounts but before hdiutil exits.
            if (attached || Directory.Exists(app))
                await RunAsync(CancellationToken.None, "/usr/bin/hdiutil", "detach", mount).ConfigureAwait(false);
            // Never recursively remove a mount point.
            if (Directory.Exists(mount))
                Directory.Delete(mount);
        }

        await RunAsync(token, "/usr/bin/codesign", "--verify", "--deep", "--strict", "-R=" + line[prefix.Length..], staged).ConfigureAwait(false);
        await RunAsync(token, "/usr/sbin/spctl", "--assess", "--type", "execute", staged).ConfigureAwait(false);
    }

    private static async Task<string> RunAsync(CancellationToken token, string tool, params string[] args)
    {
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args)
            start.ArgumentList.Add(arg);

        using var process = Process.Start(start) ?? throw new IOException($"无法启动 {tool}。");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync().ConfigureAwait(false);
            throw;
        }
        await Task.WhenAll(output, error).ConfigureAwait(false);
        if (process.ExitCode != 0)
            throw new IOException($"{tool} 失败 ({process.ExitCode}): {error.Result}");
        return output.Result + "\n" + error.Result;
    }
}
