#nullable enable
using System;
using System.Collections.Generic;
using System.IO;

namespace XIVLauncher.Common.PlatformAbstractions;

public static class UnixLaunchEnvironment
{
    public static bool TryParse(string? debug, string? text, out Dictionary<string, string> values, out int line)
    {
        values = new(StringComparer.Ordinal);
        line = 1;
        if (debug?.IndexOfAny(new[] { '\n', '\r', '\0' }) >= 0)
            return false;
        if (!string.IsNullOrWhiteSpace(debug))
            values.Add("WINEDEBUG", debug.Trim());

        using var reader = new StringReader(text ?? string.Empty);
        for (line = 1; reader.ReadLine() is { } entry; line++)
        {
            if (string.IsNullOrWhiteSpace(entry))
                continue;
            int separator = entry.IndexOf('=');
            if (separator < 1 || entry.Contains('\0'))
                return false;
            var key = entry[..separator].Trim();
            if (key.Length == 0 || char.IsAsciiDigit(key[0]) || IsReserved(key))
                return false;
            foreach (char c in key)
                if (c != '_' && !char.IsAsciiLetterOrDigit(c))
                    return false;
            if (!values.TryAdd(key, entry[(separator + 1)..]))
                return false;
        }
        return true;
    }

    private static bool IsReserved(string key) =>
        key is "WINEDEBUG" or "WINEPREFIX" or "WINEDLLPATH" or "WINESERVER" or "WINELOADER"
            or "PATH" or "HOME" or "SteamAppId" or "SteamGameId" or "UMU_ID" or "WINEMSYNC" or "MTL_HUD_ENABLED"
            || key.StartsWith("STEAM_COMPAT_", StringComparison.Ordinal)
            || key.StartsWith("DOTNET_", StringComparison.Ordinal)
            || key.StartsWith("DYLD_", StringComparison.Ordinal)
            || key.StartsWith("LD_", StringComparison.Ordinal)
            || key.StartsWith("XL_", StringComparison.Ordinal);
}
