#nullable enable
using System;
using System.Text.Json;

namespace XIVLauncher.Common.Unix;

internal sealed record LauncherRelease(string Tag, string Url, string Sha256)
{
    internal const string Feed = "https://api.github.com/repos/ottercorp/FFXIVQuickLauncher/releases";
    private const string Downloads = "https://github.com/ottercorp/FFXIVQuickLauncher/releases/download/";

    // The Windows release workflow marks even regular tags as GitHub pre-releases.
    // Compare the numeric revision in 6.9.0-0, then the optional -preview.N.
    private static (Version Version, bool Stable, long Build)? Parse(string tag)
    {
        var parts = tag.Split("-preview.", 2, StringSplitOptions.None);
        if (!Version.TryParse(parts[0].TrimStart('v').Replace('-', '.'), out var version) || version.Build < 0)
            return null;

        if (parts.Length == 1)
            return (version, true, 0);

        return long.TryParse(parts[1], out var build) && build >= 0 ? (version, false, build) : null;
    }

    internal static LauncherRelease? Select(JsonElement releases, string installedTag, string filename, bool preview)
    {
        if (Parse(installedTag) is not { } current)
            return null;

        LauncherRelease? selected = null;
        foreach (var release in releases.EnumerateArray())
        {
            var tag = release.GetProperty("tag_name").GetString();
            if (tag == null || release.GetProperty("draft").GetBoolean() ||
                Parse(tag) is not { } candidate || (!preview && !candidate.Stable) || candidate.CompareTo(current) <= 0)
                continue;

            foreach (var asset in release.GetProperty("assets").EnumerateArray())
            {
                if (!asset.GetProperty("name").ValueEquals(filename))
                    continue;

                var url = asset.GetProperty("browser_download_url").GetString();
                var digest = asset.TryGetProperty("digest", out var value) ? value.GetString() : null;
                if (url != $"{Downloads}{tag}/{filename}" || digest is not { Length: 71 } ||
                    !digest.StartsWith("sha256:", StringComparison.Ordinal) || !ValidHash(digest.AsSpan(7)))
                    continue;

                selected = new LauncherRelease(tag, url, digest[7..]);
                current = candidate;
                break;
            }
        }

        return selected;
    }

    private static bool ValidHash(ReadOnlySpan<char> value)
    {
        foreach (var c in value)
            if (!char.IsAsciiHexDigit(c))
                return false;
        return true;
    }
}
