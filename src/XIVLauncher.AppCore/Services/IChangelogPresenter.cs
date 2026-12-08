#nullable enable

using System;

namespace XIVLauncher.Services
{
    public interface IChangelogPresenter
    {
        void ShowChangelog(string? changelogText = null, bool isUpdateNotice = false);
        void ShowUpdateNotice(string version, string? changelogText = null, Action? onClosed = null);
    }
}
