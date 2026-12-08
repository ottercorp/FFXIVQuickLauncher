#nullable enable

using System;
using System.Web;
using CheapLoc;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Serilog;
using XIVLauncher.Common;
using XIVLauncher.Services;
using XIVLauncher.Support;

namespace XIVLauncher.Windows.ViewModel
{
    public class ChangeLogWindowViewModel : ViewModelBase
    {
        private readonly IShellService? _shellServiceOverride;

        private string _changelogText = string.Empty;
        private string _updateNoticeText = string.Empty;
        private bool _isUpdateNoticeVisible;

        public event EventHandler? RequestClose;

        public ChangeLogWindowViewModel()
            : this(null)
        {
        }

        public ChangeLogWindowViewModel(IShellService? shellService)
        {
            _shellServiceOverride = shellService;

            SetupLoc();

            _changelogText = ChangelogLoadingLoc;

            OpenEmailCommand = new RelayCommand(OpenEmail);
            OpenQQChannelCommand = new RelayCommand(OpenQQChannel);
            CloseCommand = new RelayCommand(Close);
        }

        private IShellService ShellService => _shellServiceOverride ?? AppServices.Shell;

        public IRelayCommand OpenEmailCommand { get; }
        public IRelayCommand OpenQQChannelCommand { get; }
        public IRelayCommand CloseCommand { get; }

        public string ChangelogText
        {
            get => _changelogText;
            set => SetProperty(ref _changelogText, value);
        }

        public string UpdateNoticeText
        {
            get => _updateNoticeText;
            set => SetProperty(ref _updateNoticeText, value);
        }

        public bool IsUpdateNoticeVisible
        {
            get => _isUpdateNoticeVisible;
            set => SetProperty(ref _isUpdateNoticeVisible, value);
        }

        public void SetChangelog(string text, bool isUpdateNotice)
        {
            ChangelogText = text ?? string.Empty;
            IsUpdateNoticeVisible = isUpdateNotice;
        }

        public void UpdateVersion(string version)
        {
            UpdateNoticeText = string.Format(UpdateNoticeLoc, version);
            IsUpdateNoticeVisible = !string.IsNullOrWhiteSpace(UpdateNoticeText);
        }

        private void OpenEmail()
        {
            // Try getting the Windows 10 "build", e.g. 1909
            var releaseId = "???";
            try
            {
                releaseId = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion",
                    "ReleaseId", "")?.ToString() ?? string.Empty;
            }
            catch
            {
                // ignored
            }

            var os = HttpUtility.HtmlEncode($"{Environment.OSVersion} - {releaseId} ({Environment.Version})");
            var lang = HttpUtility.HtmlEncode(
                (LauncherAppState.Settings?.LauncherLanguage.GetValueOrDefault(LauncherLanguage.English) ?? LauncherLanguage.English)
                .ToString());
            var wine = EnvironmentSettings.IsWine ? "Yes" : "No";

            var mailtoUrl = string.Format(
                "mailto:ottercorp@proton.me?subject=XIVLauncher%20Feedback&body=This%20is%20my%20XIVLauncher%20Feedback.%0A%0AMy%20OS%3A%0D{0}%0ALauncher%20Language%3A%0D{1}%0ARunning%20on%20Wine%3A%0D{2}",
                os, lang, wine);

            try
            {
                ShellService.OpenUrl(mailtoUrl);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to open feedback email URI");
            }
        }

        private void OpenQQChannel()
        {
            if (_shellServiceOverride != null)
            {
                _shellServiceOverride.OpenUrl("https://qun.qq.com/qqweb/qunpro/share?inviteCode=CZtWN");
                return;
            }

            SupportLinks.OpenQQChannel();
        }

        private void Close()
        {
            RequestClose?.Invoke(this, EventArgs.Empty);
        }

        public void SetupLoc()
        {
            UpdateNoticeLoc = Loc.Localize("UpdateNotice", "XIVLauncher has been updated to version {0}.");
            ChangelogLoadingLoc = Loc.Localize("ChangelogLoading", "Loading changelog...");
            ChangelogLoadingErrorLoc = Loc.Localize("ChangelogLoadingError", "Could not load changelog. Please check GitHub or Discord instead!");
            JoinDiscordLoc = Loc.Localize("JoinDiscord", "Join Discord");
            SendEmailLoc = Loc.Localize("SendEmail", "Send Email");
            EmailInfoLoc = Loc.Localize("EmailInfo", "XIVLauncher is free, open-source software - it doesn't use any telemetry or analysis tools to collect your data, but it would help a lot if you could send me a short email with your operating system, why you use XIVLauncher and, if needed, any criticism or things we can do better. Your email will be deleted immediately after evaluation and I won't ever contact you.\n\nThank you very much for using XIVLauncher!");
            ChangelogThanksLoc = Loc.Localize("ChangelogThanks", "XIVLauncher is free, open-source software supported by a variety of people from all over the world.\nThank you for sticking around!");
            OkLoc = Loc.Localize("OK", "OK");
        }

        public string UpdateNoticeLoc { get; private set; } = string.Empty;
        public string ChangelogLoadingLoc { get; set; } = string.Empty;
        public string ChangelogLoadingErrorLoc { get; set; } = string.Empty;
        public string JoinDiscordLoc { get; private set; } = string.Empty;
        public string SendEmailLoc { get; private set; } = string.Empty;
        public string EmailInfoLoc { get; private set; } = string.Empty;
        public string ChangelogThanksLoc { get; private set; } = string.Empty;
        public string OkLoc { get; private set; } = string.Empty;
    }
}