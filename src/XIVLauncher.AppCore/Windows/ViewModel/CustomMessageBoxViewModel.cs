#nullable enable

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CheapLoc;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using XIVLauncher.Common;
using XIVLauncher.Services;
using XIVLauncher.Support;

namespace XIVLauncher.Windows.ViewModel
{
    public class CustomMessageBoxViewModel : ViewModelBase, IDisposable
    {
        private readonly IUiDispatcher? _dispatcher;
        private readonly IClipboardService? _clipboard;
        private readonly IShellService? _shell;
        private readonly OfficialLauncherService _officialLauncherService;

        private CancellationTokenSource? _countdownCts;

        private string _caption = "XIVLauncherCN";
        private string _messageText = string.Empty;
        private string _descriptionText = string.Empty;
        private DialogIcon _icon = DialogIcon.None;

        private string _button1Text = string.Empty;
        private bool _isButton1Visible = true;
        private bool _isButton1Enabled = true;
        private bool _isButton1Default = true;

        private string _button2Text = string.Empty;
        private bool _isButton2Visible;
        private bool _isButton2Default;

        private string _button3Text = string.Empty;
        private bool _isButton3Visible;
        private bool _isButton3Default;

        private bool _showHelpLinks;
        private bool _showDiscordLink;
        private bool _showReportLinks;
        private bool _showOfficialLauncher;
        private bool _showNewGitHubIssue;
        private bool _showPackTroubleshooting = true;

        private DialogResult _result = DialogResult.None;
        private DialogResult _button1Result = DialogResult.OK;
        private DialogResult _button2Result = DialogResult.Cancel;
        private DialogResult _button3Result = DialogResult.Cancel;

        public event EventHandler? RequestClose;

        public CustomMessageBoxViewModel(
            DialogRequest? request = null,
            IUiDispatcher? dispatcher = null,
            IClipboardService? clipboard = null,
            IShellService? shell = null,
            OfficialLauncherService? officialLauncherService = null)
        {
            _dispatcher = dispatcher;
            _clipboard = clipboard;
            _shell = shell;
            _officialLauncherService = officialLauncherService ?? new OfficialLauncherService();

            SetupLoc();

            Button1Command = new RelayCommand(ExecuteButton1, () => IsButton1Enabled);
            Button2Command = new RelayCommand(ExecuteButton2);
            Button3Command = new RelayCommand(ExecuteButton3);
            CopyMessageTextCommand = new RelayCommand(CopyMessageText);
            OpenDiscordCommand = new RelayCommand(SupportLinks.OpenDiscord);
            OpenQQChannelCommand = new RelayCommand(SupportLinks.OpenQQChannel);
            OpenFaqCommand = new RelayCommand(SupportLinks.OpenFaq);
            OpenIntegrityReportCommand = new RelayCommand(OpenIntegrityReport);
            OpenGitHubIssueCommand = new RelayCommand(OpenGitHubIssue);
            PackTroubleshootingCommand = new AsyncRelayCommand(PackTroubleshootingAsync);
            StartOfficialLauncherCommand = new AsyncRelayCommand(StartOfficialLauncherAsync);

            if (request != null)
            {
                Configure(request);
            }
            else
            {
                Button1Text = OkLoc;
            }
        }

        public IRelayCommand Button1Command { get; }
        public IRelayCommand Button2Command { get; }
        public IRelayCommand Button3Command { get; }
        public IRelayCommand CopyMessageTextCommand { get; }
        public IRelayCommand OpenDiscordCommand { get; }
        public IRelayCommand OpenQQChannelCommand { get; }
        public IRelayCommand OpenFaqCommand { get; }
        public IRelayCommand OpenIntegrityReportCommand { get; }
        public IRelayCommand OpenGitHubIssueCommand { get; }
        public IAsyncRelayCommand PackTroubleshootingCommand { get; }
        public IAsyncRelayCommand StartOfficialLauncherCommand { get; }

        public string Caption
        {
            get => _caption;
            set => SetProperty(ref _caption, value);
        }

        public string MessageText
        {
            get => _messageText;
            set => SetProperty(ref _messageText, value);
        }

        public string DescriptionText
        {
            get => _descriptionText;
            set
            {
                if (SetProperty(ref _descriptionText, value))
                {
                    OnPropertyChanged(nameof(HasDescription));
                }
            }
        }

        public bool HasDescription => !string.IsNullOrWhiteSpace(DescriptionText);

        public DialogIcon Icon
        {
            get => _icon;
            set => SetProperty(ref _icon, value);
        }

        public string Button1Text
        {
            get => _button1Text;
            set => SetProperty(ref _button1Text, value);
        }

        public bool IsButton1Visible
        {
            get => _isButton1Visible;
            set => SetProperty(ref _isButton1Visible, value);
        }

        public bool IsButton1Enabled
        {
            get => _isButton1Enabled;
            set
            {
                if (SetProperty(ref _isButton1Enabled, value))
                {
                    Button1Command.NotifyCanExecuteChanged();
                }
            }
        }

        public bool IsButton1Default
        {
            get => _isButton1Default;
            set => SetProperty(ref _isButton1Default, value);
        }

        public string Button2Text
        {
            get => _button2Text;
            set => SetProperty(ref _button2Text, value);
        }

        public bool IsButton2Visible
        {
            get => _isButton2Visible;
            set => SetProperty(ref _isButton2Visible, value);
        }

        public bool IsButton2Default
        {
            get => _isButton2Default;
            set => SetProperty(ref _isButton2Default, value);
        }

        public string Button3Text
        {
            get => _button3Text;
            set => SetProperty(ref _button3Text, value);
        }

        public bool IsButton3Visible
        {
            get => _isButton3Visible;
            set => SetProperty(ref _isButton3Visible, value);
        }

        public bool IsButton3Default
        {
            get => _isButton3Default;
            set => SetProperty(ref _isButton3Default, value);
        }

        public bool ShowHelpLinks
        {
            get => _showHelpLinks;
            set => SetProperty(ref _showHelpLinks, value);
        }

        public bool ShowDiscordLink
        {
            get => _showDiscordLink;
            set => SetProperty(ref _showDiscordLink, value);
        }

        public bool ShowReportLinks
        {
            get => _showReportLinks;
            set => SetProperty(ref _showReportLinks, value);
        }

        public bool ShowOfficialLauncher
        {
            get => _showOfficialLauncher;
            set => SetProperty(ref _showOfficialLauncher, value);
        }

        public bool ShowNewGitHubIssue
        {
            get => _showNewGitHubIssue;
            set => SetProperty(ref _showNewGitHubIssue, value);
        }

        public bool ShowPackTroubleshooting
        {
            get => _showPackTroubleshooting;
            set => SetProperty(ref _showPackTroubleshooting, value);
        }

        public DialogResult Result
        {
            get => _result;
            private set => SetProperty(ref _result, value);
        }

        public string OfficialLauncherLoc { get; private set; } = string.Empty;
        public string JoinDiscordLoc { get; private set; } = string.Empty;
        public string OpenIntegrityReportLoc { get; private set; } = string.Empty;
        public string OpenFaqLoc { get; private set; } = string.Empty;
        public string ReportErrorLoc { get; private set; } = string.Empty;
        public string OkLoc { get; private set; } = string.Empty;
        public string YesWithShortcutLoc { get; private set; } = string.Empty;
        public string NoWithShortcutLoc { get; private set; } = string.Empty;
        public string CancelWithShortcutLoc { get; private set; } = string.Empty;
        public string CopyWithShortcutLoc { get; private set; } = string.Empty;

        public void Configure(DialogRequest request)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            CancelCountdown();

            Caption = string.IsNullOrEmpty(request.Caption) ? "XIVLauncherCN" : request.Caption;
            MessageText = request.Text ?? string.Empty;
            DescriptionText = request.Description ?? string.Empty;
            Icon = request.Icon;

            ShowOfficialLauncher = OperatingSystem.IsWindows() && request.ShowOfficialLauncher;
            ShowDiscordLink = request.ShowDiscordLink;
            ShowHelpLinks = request.ShowHelpLinks;
            ShowReportLinks = request.ShowIntegrityReportLinks;
            ShowNewGitHubIssue = request.ShowNewGitHubIssue;
            ShowPackTroubleshooting = true;

            var defaultResult = request.DefaultResult != DialogResult.None
                ? request.DefaultResult
                : request.Buttons switch
                {
                    DialogButtons.OK => DialogResult.OK,
                    DialogButtons.OKCancel => DialogResult.OK,
                    DialogButtons.YesNoCancel => DialogResult.Yes,
                    DialogButtons.YesNo => DialogResult.Yes,
                    _ => throw new ArgumentOutOfRangeException(nameof(request.Buttons), request.Buttons, null),
                };

            var cancelResult = request.CancelResult != DialogResult.None
                ? request.CancelResult
                : request.Buttons switch
                {
                    DialogButtons.OK => DialogResult.OK,
                    DialogButtons.OKCancel => DialogResult.Cancel,
                    DialogButtons.YesNoCancel => DialogResult.Cancel,
                    DialogButtons.YesNo => DialogResult.No,
                    _ => throw new ArgumentOutOfRangeException(nameof(request.Buttons), request.Buttons, null),
                };

            Result = cancelResult;

            IsButton1Enabled = true;
            IsButton1Default = false;
            IsButton2Default = false;
            IsButton3Default = false;

            switch (request.Buttons)
            {
                case DialogButtons.OK:
                    _button1Result = DialogResult.OK;
                    Button1Text = request.OkButtonText ?? OkLoc;
                    IsButton1Visible = true;
                    IsButton2Visible = false;
                    IsButton3Visible = false;

                    if (defaultResult != DialogResult.OK)
                        throw new ArgumentOutOfRangeException(nameof(request.DefaultResult), defaultResult, null);

                    IsButton1Default = true;
                    break;

                case DialogButtons.OKCancel:
                    _button1Result = DialogResult.OK;
                    _button2Result = DialogResult.Cancel;
                    Button1Text = request.OkButtonText ?? OkLoc;
                    Button2Text = request.CancelButtonText ?? CancelWithShortcutLoc;
                    IsButton1Visible = true;
                    IsButton2Visible = true;
                    IsButton3Visible = false;

                    switch (defaultResult)
                    {
                        case DialogResult.OK:
                            IsButton1Default = true;
                            break;
                        case DialogResult.Cancel:
                            IsButton2Default = true;
                            break;
                        default:
                            throw new ArgumentOutOfRangeException(nameof(request.DefaultResult), defaultResult, null);
                    }

                    break;

                case DialogButtons.YesNoCancel:
                    _button1Result = DialogResult.Yes;
                    _button2Result = DialogResult.No;
                    _button3Result = DialogResult.Cancel;
                    Button1Text = request.YesButtonText ?? YesWithShortcutLoc;
                    Button2Text = request.NoButtonText ?? NoWithShortcutLoc;
                    Button3Text = request.CancelButtonText ?? CancelWithShortcutLoc;
                    IsButton1Visible = true;
                    IsButton2Visible = true;
                    IsButton3Visible = true;

                    switch (defaultResult)
                    {
                        case DialogResult.Yes:
                            IsButton1Default = true;
                            break;
                        case DialogResult.No:
                            IsButton2Default = true;
                            break;
                        case DialogResult.Cancel:
                            IsButton3Default = true;
                            break;
                        default:
                            throw new ArgumentOutOfRangeException(nameof(request.DefaultResult), defaultResult, null);
                    }

                    break;

                case DialogButtons.YesNo:
                    _button1Result = DialogResult.Yes;
                    _button2Result = DialogResult.No;
                    var yesBaseText = request.YesButtonText ?? YesWithShortcutLoc;
                    Button1Text = yesBaseText;
                    Button2Text = request.NoButtonText ?? NoWithShortcutLoc;
                    IsButton1Visible = true;
                    IsButton2Visible = true;
                    IsButton3Visible = false;

                    switch (defaultResult)
                    {
                        case DialogResult.Yes:
                            IsButton1Default = true;
                            break;
                        case DialogResult.No:
                            IsButton2Default = true;
                            break;
                        default:
                            throw new ArgumentOutOfRangeException(nameof(request.DefaultResult), defaultResult, null);
                    }

                    if (request.YesCountDownSeconds > 0)
                    {
                        StartYesCountdown(yesBaseText, request.YesCountDownSeconds);
                    }

                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(request.Buttons), request.Buttons, null);
            }
        }

        public void CancelCountdown()
        {
            var cts = Interlocked.Exchange(ref _countdownCts, null);
            if (cts == null)
                return;

            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                cts.Dispose();
            }
        }

        public void Dispose()
        {
            CancelCountdown();
            GC.SuppressFinalize(this);
        }

        private void SetupLoc()
        {
            OfficialLauncherLoc = Loc.Localize("StartOfficialLauncher", "Official Launcher");
            JoinDiscordLoc = Loc.Localize("JoinDiscord", "Join Discord");
            OpenIntegrityReportLoc = Loc.Localize("OpenIntegrityReport", "Open Integrity Report");
            OpenFaqLoc = Loc.Localize("OpenFaq", "Open FAQ");
            ReportErrorLoc = Loc.Localize("ReportError", "Report error");
            OkLoc = Loc.Localize("OK", "OK");
            YesWithShortcutLoc = Loc.Localize("Yes", "_Yes");
            NoWithShortcutLoc = Loc.Localize("No", "_No");
            CancelWithShortcutLoc = Loc.Localize("Cancel", "_Cancel");
            CopyWithShortcutLoc = Loc.Localize("Copy", "_Copy");
        }

        private void StartYesCountdown(string baseText, float countDownSeconds)
        {
            IsButton1Enabled = false;
            Button1Text = $"{baseText} ({countDownSeconds})";

            var cts = new CancellationTokenSource();
            var previous = Interlocked.Exchange(ref _countdownCts, cts);
            previous?.Cancel();
            previous?.Dispose();

            _ = RunYesCountdownAsync(baseText, countDownSeconds, cts.Token);
        }

        private async Task RunYesCountdownAsync(string baseText, float countDownSeconds, CancellationToken cancellationToken)
        {
            try
            {
                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
                var remaining = countDownSeconds;

                while (remaining > 0 && await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                {
                    remaining -= 1;
                    if (remaining <= 0)
                        break;

                    var current = remaining;
                    RunOnUiThread(() => Button1Text = $"{baseText} ({current})");
                }

                if (!cancellationToken.IsCancellationRequested)
                {
                    RunOnUiThread(() =>
                    {
                        Button1Text = baseText;
                        IsButton1Enabled = true;
                    });
                }
            }
            catch (OperationCanceledException)
            {
                // Countdown cancelled when dialog closed.
            }
        }

        private void RunOnUiThread(Action action)
        {
            var dispatcher = _dispatcher ?? (AppServices.IsInitialized ? AppServices.Dispatcher : null);
            if (dispatcher == null || dispatcher.CheckAccess())
            {
                action();
                return;
            }

            dispatcher.Post(action);
        }

        private void ExecuteButton1()
        {
            Result = _button1Result;
            CancelCountdown();
            RequestClose?.Invoke(this, EventArgs.Empty);
        }

        private void ExecuteButton2()
        {
            Result = _button2Result;
            CancelCountdown();
            RequestClose?.Invoke(this, EventArgs.Empty);
        }

        private void ExecuteButton3()
        {
            Result = _button3Result;
            CancelCountdown();
            RequestClose?.Invoke(this, EventArgs.Empty);
        }

        private void CopyMessageText()
        {
            (_clipboard ?? AppServices.Clipboard).SetText(MessageText ?? string.Empty);
        }

        private void OpenIntegrityReport()
        {
            (_shell ?? AppServices.Shell).OpenUrl(Path.Combine(Paths.RoamingPath, "integrityreport.txt"));
        }

        private void OpenGitHubIssue()
        {
            (_shell ?? AppServices.Shell).OpenUrl($"{LauncherAppState.REPO_URL}/issues/new?assignees=octocat&labels=bug%2Ctriage&template=bugreport.yml");
        }

        private async Task PackTroubleshootingAsync()
        {
            try
            {
                await PackGenerator.PackAndShowMessageAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to pack troubleshooting data");
            }
        }

        private async Task StartOfficialLauncherAsync()
        {
            try
            {
                await _officialLauncherService.StartOfficialLauncherAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to start official launcher");
            }
        }
    }
}
