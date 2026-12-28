#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using XIVLauncher.Common.PlatformAbstractions;

namespace XIVLauncher.Common.Unix.Compatibility;

public sealed class MacWine : UnixGameRuntime
{
    internal const string DefaultDllOverrides = "msquic=;icuuc=d;mscoree=n,b;d3dcompiler_47=n,b";

    private string? wine;
    private string? prefix;
    private string? frameworks;
    private MacDxmtOptions dxmtOptions = new();

    public override string PathHint => "Wine 路径（目录或 wine / wine64 文件，留空自动下载 Wine 和 DXMT）";

    public override void ConfigureMacDxmt(MacDxmtOptions options)
        => dxmtOptions = NormalizeDxmtOptions(options);

    internal void ConfigureForTest(string winePath, string winePrefix, string? frameworksPath = null)
    {
        wine = winePath;
        prefix = winePrefix;
        frameworks = frameworksPath;
    }

    public override async Task PrepareAsync(string? customPath, DirectoryInfo gameDirectory,
        Action<string> progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(customPath))
        {
            wine = RequireExecutable(await MacWineInstaller.EnsureInstalledAsync(progress, cancellationToken).ConfigureAwait(false));
            frameworks = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(wine)!, "..", "Frameworks"));
        }
        else
        {
            wine = RequireExecutable(FindWine(customPath) ?? customPath);
            frameworks = null;
        }

        prefix = Directory.CreateDirectory(Path.Combine(Paths.RoamingPath, "wineprefix")).FullName;
        await WineFontFallback.EnsureAsync(prefix, CreateRegExeStartInfo, progress, cancellationToken,
            ensureZhCnLocale: true).ConfigureAwait(false);

        await EnsureModifierKeysAsync(prefix, cancellationToken).ConfigureAwait(false);
    }

    // Match the default modifier mappings in XIV on Mac's winemac.drv.
    private const string MacDriverKey = @"HKCU\Software\Wine\Mac Driver";

    internal static List<string> ModifierKeysToEnable(IEnumerable<string> lines)
    {
        var keys = new List<string> { "LeftOptionIsAlt", "RightOptionIsAlt", "LeftCommandIsCtrl", "RightCommandIsCtrl" };
        var inDriver = false;
        foreach (var line in lines)
        {
            if (line.StartsWith('['))
            {
                if (inDriver)
                    break;

                // Wine appends a timestamp to the section header in user.reg.
                inDriver = line.StartsWith(@"[Software\\Wine\\Mac Driver]", StringComparison.OrdinalIgnoreCase);
            }
            else if (inDriver)
            {
                keys.RemoveAll(name => line.Equals($"\"{name}\"=\"y\"", StringComparison.OrdinalIgnoreCase));
            }
        }

        return keys;
    }

    private async Task EnsureModifierKeysAsync(string prefixPath, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var userReg = Path.Combine(prefixPath, "user.reg");
            var lines = File.Exists(userReg) ? File.ReadLines(userReg) : Array.Empty<string>();
            foreach (var name in ModifierKeysToEnable(lines))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var add = await WineFontFallback.RunProcessAsync(
                    CreateRegExeStartInfo(new[] { "add", MacDriverKey, "/v", name, "/t", "REG_SZ", "/d", "y", "/f" }),
                    TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false);
                if (add.ExitCode != 0)
                    Log.Warning("Wine Mac Driver: failed to set {Name}: {Error}", name, add.StandardError.Trim());
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not configure Wine modifier keys for FFXIV");
        }
    }

    private static string? FindWine(string path)
    {
        if (File.Exists(path))
            return path;

        foreach (var bin in new[] { "Contents/Resources/wine/bin", "bin", "" })
        foreach (var name in new[] { "wine64", "wine" })
        {
            var file = Path.Combine(path, bin, name);
            if (File.Exists(file))
                return Path.GetFullPath(file);
        }
        return null;
    }

    protected override ProcessStartInfo CreateBaseStartInfo()
    {
        var info = new ProcessStartInfo(wine ?? throw new InvalidOperationException("Wine 尚未初始化。"));
        var env = info.Environment;
        var dllPath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(wine)!, "..", "lib", "wine"));
        if (Directory.Exists(dllPath))
            env["WINEDLLPATH"] = dllPath;

        if (frameworks != null)
        {
            var gst = Path.Combine(frameworks, "GStreamer.framework", "Versions", "1.0");
            env["DYLD_FALLBACK_LIBRARY_PATH"] = $"{frameworks}:{gst}/lib:/usr/local/lib:/usr/lib";
            env["GST_PLUGIN_PATH"] = Path.Combine(gst, "lib", "gstreamer-1.0");
            env["GST_PLUGIN_SCANNER"] = Path.Combine(gst, "libexec", "gstreamer-1.0", "gst-plugin-scanner");
        }

        env["WINEPREFIX"] = prefix;
        env["WINEMSYNC"] = "1";
        env["DXMT_ENABLE_NVEXT"] = "1";
        ApplyDxmtEnvironment(env, dxmtOptions);
        env["MVK_CONFIG_LOG_LEVEL"] = "mvk_error";
        env["DOTNET_EnableWriteXorExecute"] = "0";
        env["LANG"] = "zh_CN.UTF-8";
        env["XL_WINEONLINUX"] = env["XL_WINEONMAC"] = "true";
        env["WINEDLLOVERRIDES"] = env.TryGetValue("WINEDLLOVERRIDES", out var existingOverrides) && !string.IsNullOrWhiteSpace(existingOverrides)
            ? $"{DefaultDllOverrides};{existingOverrides}"
            : DefaultDllOverrides;
        return info;
    }

    protected override IReadOnlyList<string> CreateExecutableArguments(string executable)
        => new[] { executable };

    protected override string FormatExecutableArguments(string executable)
        => $"\"{executable}\"";

    protected internal override ProcessStartInfo CreateRegExeStartInfo(IReadOnlyList<string> arguments)
    {
        var regArgs = new List<string>(arguments.Count + 1) { "reg.exe" };
        regArgs.AddRange(arguments);
        return CreateToolStartInfo(regArgs);
    }

    internal static MacDxmtOptions NormalizeDxmtOptions(MacDxmtOptions? options)
    {
        if (options == null)
            return new MacDxmtOptions();

        var factor = double.IsFinite(options.MetalFxSpatialUpscaleFactor) && options.MetalFxSpatialUpscaleFactor >= 1.0
            ? Math.Min(options.MetalFxSpatialUpscaleFactor, 4.0)
            : 2.0;
        var maxFrameRate = Math.Max(0, options.MaxFrameRate);
        return new MacDxmtOptions(options.MetalFxSpatialEnabled, factor, maxFrameRate);
    }

    private static void ApplyDxmtEnvironment(IDictionary<string, string?> env, MacDxmtOptions options)
    {
        env["DXMT_METALFX_SPATIAL_SWAPCHAIN"] = options.MetalFxSpatialEnabled ? "1" : "0";

        var configuredParts = new List<string>(2);
        if (options.MetalFxSpatialEnabled)
        {
            var factorText = options.MetalFxSpatialUpscaleFactor.ToString("0.0#", CultureInfo.InvariantCulture);
            configuredParts.Add($"d3d11.metalSpatialUpscaleFactor={factorText}");
        }

        if (options.MaxFrameRate > 0)
            configuredParts.Add($"d3d11.preferredMaxFrameRate={options.MaxFrameRate.ToString(CultureInfo.InvariantCulture)}");

        if (configuredParts.Count == 0)
            return;

        var configured = string.Join(";", configuredParts) + ";";
        if (env.TryGetValue("DXMT_CONFIG", out var existing) && !string.IsNullOrWhiteSpace(existing))
        {
            var trimmed = existing.TrimEnd(';', ' ');
            env["DXMT_CONFIG"] = trimmed.Length > 0 ? $"{trimmed};{configured}" : configured;
        }
        else
        {
            env["DXMT_CONFIG"] = configured;
        }
    }
}
