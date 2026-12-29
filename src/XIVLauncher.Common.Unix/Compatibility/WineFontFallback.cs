#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;

namespace XIVLauncher.Common.Unix.Compatibility;

internal sealed record WineFontFallbackEntry(string FileName, string FamilyName)
{
    public string RegistryValue => $"{FileName},{FamilyName}";
}

internal sealed record HostCjkFont(string SourcePath, string FamilyName);

internal static class WineFontFallback
{
    private const string FallbackFileStem = "XIVLauncherCJKFallback";
    private const string FontLinkKey = @"HKLM\Software\Microsoft\Windows NT\CurrentVersion\FontLink\SystemLink";
    private const string SystemRegSection = @"[Software\\Microsoft\\Windows NT\\CurrentVersion\\FontLink\\SystemLink]";
    private const string DesktopKey = @"HKCU\Control Panel\Desktop";
    private const string UserRegDesktopSection = @"[Control Panel\\Desktop]";
    private const string NlsCodePageKey = @"HKLM\System\CurrentControlSet\Control\Nls\CodePage";
    private const string SystemRegNlsCodePageSection = @"[System\\ControlSet001\\Control\\Nls\\Codepage]";
    private const string NlsLanguageKey = @"HKLM\System\CurrentControlSet\Control\Nls\Language";
    private const string SystemRegNlsLanguageSection = @"[System\\ControlSet001\\Control\\Nls\\Language]";

    private static readonly string[] DefaultTahomaEntries =
    {
        "MSGOTHIC.TTC,MS UI Gothic",
        "MINGLIU.TTC,PMingLiu",
        "SIMSUN.TTC,SimSun",
        "GULIM.TTC,Gulim",
        "YUGOTHM.TTC,Yu Gothic UI",
        "MSJH.TTC,Microsoft JhengHei UI",
        "MSYH.TTC,Microsoft YaHei UI",
        "MALGUN.TTF,Malgun Gothic",
        "SEGUISYM.TTF,Segoe UI Symbol",
    };

    private static readonly string[] KnownCjkFamilies =
    {
        "SimSun",
        "NSimSun",
        "Microsoft YaHei",
        "Microsoft YaHei UI",
        "MS UI Gothic",
        "PMingLiU",
        "MingLiU",
        "Microsoft JhengHei",
        "Microsoft JhengHei UI",
        "Malgun Gothic",
        "Yu Gothic UI",
        "Batang",
    };

    internal static async Task EnsureAsync(string prefixPath,
        Func<IReadOnlyList<string>, ProcessStartInfo> createRegStartInfo,
        Action<string>? progress = null,
        CancellationToken cancellationToken = default,
        bool ensureCjkFallback = true,
        bool ensureZhCnLocale = false)
    {
        try
        {
            var needsLocaleFix = ensureZhCnLocale && NeedsZhCnLocaleFix(prefixPath);
            var needsFallback = ensureCjkFallback && !HasUsableFallback(prefixPath);
            var needsFontSmoothing = NeedsFontSmoothingFix(prefixPath);
            if (!needsLocaleFix && !needsFallback && !needsFontSmoothing)
                return;

            cancellationToken.ThrowIfCancellationRequested();
            progress?.Invoke("正在配置 Wine 运行环境，首次需要 20 秒左右");

            if (needsLocaleFix)
            {
                await EnsureZhCnLocaleAsync(createRegStartInfo, cancellationToken).ConfigureAwait(false);
                // Switching locale on an existing prefix can reset Wine's default FontLink\SystemLink entries.
                needsFallback = ensureCjkFallback && !HasUsableFallback(prefixPath);
                needsFontSmoothing = NeedsFontSmoothingFix(prefixPath);
            }

            if (needsFallback)
            {
                await EnsureCjkFallbackAsync(prefixPath, createRegStartInfo, cancellationToken).ConfigureAwait(false);
                // Proton may create the prefix and apply its defaults during the reg.exe query.
                needsFontSmoothing = NeedsFontSmoothingFix(prefixPath);
            }

            if (needsFontSmoothing)
                await EnableClearTypeAsync(createRegStartInfo, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Wine font configuration: failed to configure prefix {Prefix}", prefixPath);
        }
    }

    private static async Task EnsureCjkFallbackAsync(string prefixPath,
        Func<IReadOnlyList<string>, ProcessStartInfo> createRegStartInfo,
        CancellationToken cancellationToken)
    {
        var query = await RunProcessAsync(
            createRegStartInfo(new[] { "query", FontLinkKey, "/v", "Tahoma" }),
            TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false);

        // Proton creates its prefix (and links its bundled CJK fonts) on the first invocation.
        if (HasUsableFallback(prefixPath))
            return;

        var entries = ParseTahomaEntries(query.StandardOutput);
        if (entries.Count == 0)
            entries = ReadTahomaEntries(Path.Combine(prefixPath, "system.reg")) ?? new List<string>(DefaultTahomaEntries);

        var hostFont = FindHostFont();
        if (hostFont == null)
        {
            Log.Warning("Wine CJK font fallback: no usable host CJK font was found; leaving prefix {Prefix} unchanged", prefixPath);
            return;
        }

        var fallbackFileName = FallbackFileStem + NormalizeExtension(hostFont.SourcePath);
        EnsureFallbackFontFile(prefixPath, hostFont.SourcePath, fallbackFileName);

        var mergedEntries = MergeTahomaEntries(entries, new WineFontFallbackEntry(fallbackFileName, hostFont.FamilyName));
        var add = await RunProcessAsync(
            createRegStartInfo(new[]
            {
                "add", FontLinkKey, "/v", "Tahoma", "/t", "REG_MULTI_SZ",
                "/d", string.Join("\\0", mergedEntries), "/f"
            }),
            TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false);

        if (add.ExitCode != 0)
            Log.Warning("Wine CJK font fallback: reg.exe add failed with exit code {ExitCode}: {Error}", add.ExitCode, add.StandardError.Trim());
        else
            Log.Information("Wine CJK font fallback: added {Font} ({Family}) to Tahoma SystemLink in {Prefix}", fallbackFileName, hostFont.FamilyName, prefixPath);
    }

    private static async Task EnsureZhCnLocaleAsync(Func<IReadOnlyList<string>, ProcessStartInfo> createRegStartInfo,
        CancellationToken cancellationToken)
    {
        var entries = new (string Key, string ValueName, string Data)[]
        {
            (NlsCodePageKey, "ACP", "936"),
            (NlsCodePageKey, "OEMCP", "936"),
            (NlsCodePageKey, "MACCP", "10008"),
            (NlsLanguageKey, "Default", "0804"),
        };

        var allSucceeded = true;
        foreach (var (key, valueName, data) in entries)
        {
            var add = await RunProcessAsync(
                createRegStartInfo(new[] { "add", key, "/v", valueName, "/t", "REG_SZ", "/d", data, "/f" }),
                TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false);
            if (add.ExitCode != 0)
            {
                allSucceeded = false;
                Log.Warning("Wine locale: reg.exe add {Key}\\{Name}={Data} failed with exit code {ExitCode}: {Error}",
                    key, valueName, data, add.ExitCode, add.StandardError.Trim());
            }
        }

        if (allSucceeded)
            Log.Information("Wine locale: configured zh_CN codepage (ACP/OEMCP=936, MACCP=10008, Default=0804)");
    }

    internal static bool NeedsZhCnLocaleFix(string prefixPath)
    {
        var systemRegPath = Path.Combine(prefixPath, "system.reg");
        if (!File.Exists(systemRegPath))
            return true;

        string? acp = null;
        string? oemcp = null;
        string? maccp = null;
        string? defaultLang = null;

        try
        {
            var section = 0; // 1 = Nls\Codepage, 2 = Nls\Language
            foreach (var rawLine in File.ReadLines(systemRegPath))
            {
                var line = rawLine.TrimEnd('\r');
                if (line.StartsWith('['))
                {
                    var headerEnd = line.IndexOf(']');
                    var header = headerEnd > 0 ? line[..(headerEnd + 1)] : line;
                    if (header.Equals(SystemRegNlsCodePageSection, StringComparison.OrdinalIgnoreCase))
                        section = 1;
                    else if (header.Equals(SystemRegNlsLanguageSection, StringComparison.OrdinalIgnoreCase))
                        section = 2;
                    else
                        section = 0;
                    continue;
                }

                if (section == 1)
                {
                    if (TryReadRegStringValue(line, "ACP", out var v)) acp = v;
                    else if (TryReadRegStringValue(line, "OEMCP", out v)) oemcp = v;
                    else if (TryReadRegStringValue(line, "MACCP", out v)) maccp = v;
                }
                else if (section == 2)
                {
                    if (TryReadRegStringValue(line, "Default", out var v)) defaultLang = v;
                }
            }
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }

        return !string.Equals(acp, "936", StringComparison.Ordinal)
               || !string.Equals(oemcp, "936", StringComparison.Ordinal)
               || !string.Equals(maccp, "10008", StringComparison.Ordinal)
               || !string.Equals(defaultLang, "0804", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryReadRegStringValue(string line, string valueName, out string value)
    {
        var prefix = $"\"{valueName}\"=\"";
        if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && line.EndsWith('"') && line.Length > prefix.Length)
        {
            value = line[prefix.Length..^1];
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static async Task EnableClearTypeAsync(Func<IReadOnlyList<string>, ProcessStartInfo> createRegStartInfo,
        CancellationToken cancellationToken)
    {
        var add = await RunProcessAsync(
            createRegStartInfo(new[]
            {
                "add", DesktopKey, "/v", "FontSmoothingType", "/t", "REG_DWORD", "/d", "2", "/f"
            }),
            TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false);

        if (add.ExitCode != 0)
            Log.Warning("Wine font smoothing: reg.exe add failed with exit code {ExitCode}: {Error}", add.ExitCode, add.StandardError.Trim());
        else
            Log.Information("Wine font smoothing: enabled ClearType (FontSmoothingType=2)");
    }

    internal static bool NeedsFontSmoothingFix(string prefixPath)
    {
        var userRegPath = Path.Combine(prefixPath, "user.reg");
        if (!File.Exists(userRegPath))
            return true;

        try
        {
            var inSection = false;
            foreach (var rawLine in File.ReadLines(userRegPath))
            {
                var line = rawLine.TrimEnd('\r');
                if (line.StartsWith('['))
                {
                    var headerEnd = line.IndexOf(']');
                    var header = headerEnd > 0 ? line[..(headerEnd + 1)] : line;
                    inSection = header.Equals(UserRegDesktopSection, StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                if (!inSection)
                    continue;

                const string valuePrefix = "\"FontSmoothingType\"=dword:";
                if (!line.StartsWith(valuePrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                var rawValue = line[valuePrefix.Length..].Trim();
                return !uint.TryParse(rawValue, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value) || value != 2;
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return true;
    }

    internal static bool HasUsableFallback(string prefixPath)
    {
        var entries = ReadTahomaEntries(Path.Combine(prefixPath, "system.reg"));
        if (entries == null || entries.Count == 0)
            return false;

        var fontsDir = Path.Combine(prefixPath, "drive_c", "windows", "Fonts");
        var fontFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(fontsDir))
        {
            foreach (var path in Directory.EnumerateFiles(fontsDir))
                fontFiles[Path.GetFileName(path)] = path;
        }

        foreach (var entry in entries)
        {
            var comma = entry.IndexOf(',');
            if (comma <= 0)
                continue;

            var fileName = entry[..comma].Trim();
            var family = entry[(comma + 1)..].Trim();
            if (fileName.Length == 0 || family.Length == 0)
                continue;
            if (!fontFiles.TryGetValue(fileName, out var fontPath) || !File.Exists(fontPath))
                continue;

            if (fileName.StartsWith(FallbackFileStem, StringComparison.OrdinalIgnoreCase))
                return true;

            if (KnownCjkFamilies.Any(familyName =>
                    family.Equals(familyName, StringComparison.OrdinalIgnoreCase) ||
                    family.StartsWith(familyName + " ", StringComparison.OrdinalIgnoreCase)))
                return true;
        }

        return false;
    }

    internal static List<string> ParseTahomaEntries(string? regQueryOutput)
    {
        var entries = new List<string>();
        if (string.IsNullOrWhiteSpace(regQueryOutput))
            return entries;

        const string marker = "REG_MULTI_SZ";
        foreach (var rawLine in regQueryOutput.Replace("\r", "").Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
                continue;

            var index = line.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
                continue;

            var value = line[(index + marker.Length)..].Trim();
            entries.AddRange(SplitMultiString(value));
            break;
        }

        return entries;
    }

    internal static List<string>? ReadTahomaEntries(string systemRegPath)
    {
        if (!File.Exists(systemRegPath))
            return null;

        try
        {
            var inSection = false;
            foreach (var rawLine in File.ReadLines(systemRegPath))
            {
                var line = rawLine.TrimEnd('\r');
                if (line.StartsWith('['))
                {
                    var headerEnd = line.IndexOf(']');
                    var header = headerEnd > 0 ? line[..(headerEnd + 1)] : line;
                    inSection = header.Equals(SystemRegSection, StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                if (!inSection)
                    continue;

                const string valuePrefix = "\"Tahoma\"=str(7):\"";
                if (!line.StartsWith(valuePrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                var value = line[valuePrefix.Length..];
                if (value.EndsWith('"'))
                    value = value[..^1];
                return SplitMultiString(value).ToList();
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return null;
    }

    internal static List<string> MergeTahomaEntries(IEnumerable<string> existingEntries, WineFontFallbackEntry fallback)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawEntry in existingEntries)
        {
            var entry = rawEntry.Trim();
            if (entry.Length == 0)
                continue;

            var comma = entry.IndexOf(',');
            var fileName = comma > 0 ? entry[..comma].Trim() : entry;
            if (fileName.StartsWith(FallbackFileStem, StringComparison.OrdinalIgnoreCase))
                continue;

            if (seen.Add(entry))
                result.Add(entry);
        }

        var fallbackValue = fallback.RegistryValue;
        if (seen.Add(fallbackValue))
            result.Add(fallbackValue);

        return result;
    }

    internal static HostCjkFont? FindHostFont()
    {
        if (OperatingSystem.IsMacOS())
            return FindMacFont();
        if (OperatingSystem.IsLinux())
            return FindLinuxFont();
        return null;
    }

    private static HostCjkFont? FindMacFont()
    {
        foreach (var path in new[]
                 {
                     "/System/Library/Fonts/Supplemental/Arial Unicode.ttf",
                     "/Library/Fonts/Arial Unicode.ttf",
                 })
        {
            if (File.Exists(path))
                return new HostCjkFont(path, "Arial Unicode MS");
        }

        return null;
    }

    private static HostCjkFont? FindLinuxFont()
    {
        foreach (var pattern in new[] { "sans-serif:lang=zh-cn", "serif:lang=zh-cn", "sans-serif:lang=zh" })
        {
            var output = RunCapture("fc-match", new[] { "-f", "%{file}\n%{family}\n%{lang}\n", pattern }, TimeSpan.FromSeconds(5));
            if (string.IsNullOrWhiteSpace(output))
                continue;

            var lines = output.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length < 2)
                continue;

            var path = lines[0].Trim();
            var family = lines[1].Split(',')[0].Trim();
            var languages = lines.Length > 2 ? lines[2] : string.Empty;
            if (!File.Exists(path) || string.IsNullOrWhiteSpace(family) || !SupportsChinese(languages))
                continue;

            return new HostCjkFont(path, family);
        }

        return null;
    }

    private static bool SupportsChinese(string languages)
    {
        if (string.IsNullOrWhiteSpace(languages))
            return false;

        foreach (var language in languages.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            if (language.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static string? RunCapture(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout)
    {
        try
        {
            var info = new ProcessStartInfo(fileName)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            foreach (var argument in arguments)
                info.ArgumentList.Add(argument);

            using var process = Process.Start(info);
            if (process == null)
                return null;

            var outputTask = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit((int)timeout.TotalMilliseconds))
            {
                try { process.Kill(entireProcessTree: true); } catch { /* ignored */ }
                return null;
            }

            return outputTask.GetAwaiter().GetResult();
        }
        catch
        {
            return null;
        }
    }

    internal static async Task<(int ExitCode, string StandardOutput, string StandardError)> RunProcessAsync(
        ProcessStartInfo startInfo, TimeSpan timeout, CancellationToken cancellationToken)
    {
        startInfo.UseShellExecute = false;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.CreateNoWindow = true;

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
            throw new InvalidOperationException($"无法启动 {startInfo.FileName}");

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch
            {
                // ignored
            }

            if (cancellationToken.IsCancellationRequested)
                throw;

            throw new TimeoutException($"等待 {Path.GetFileName(startInfo.FileName)} 超时。");
        }

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        return (process.ExitCode, stdout, stderr);
    }

    private static void EnsureFallbackFontFile(string prefixPath, string sourcePath, string fileName)
    {
        var fontsDir = Path.Combine(prefixPath, "drive_c", "windows", "Fonts");
        Directory.CreateDirectory(fontsDir);
        var targetPath = Path.Combine(fontsDir, fileName);

        try
        {
            var info = new FileInfo(targetPath);
            if (info.LinkTarget != null)
            {
                if (string.Equals(info.LinkTarget, sourcePath, StringComparison.Ordinal))
                    return;
                info.Delete();
            }
            else if (info.Exists)
            {
                info.Delete();
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        try
        {
            File.CreateSymbolicLink(targetPath, sourcePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            Log.Debug("Wine CJK font fallback: cannot symlink {Source} to {Target}, copying instead: {Message}", sourcePath, targetPath, ex.Message);
            File.Copy(sourcePath, targetPath, overwrite: true);
        }
    }

    private static string NormalizeExtension(string path)
    {
        var extension = Path.GetExtension(path);
        return string.IsNullOrWhiteSpace(extension) ? ".ttf" : extension.ToLowerInvariant();
    }

    private static IEnumerable<string> SplitMultiString(string value)
    {
        foreach (var item in value.Split(new[] { "\\0" }, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = item.Trim();
            if (trimmed.Length > 0)
                yield return trimmed;
        }
    }
}
