#nullable enable

using System;
using System.Threading.Tasks;
using CheapLoc;
using XIVLauncher.Common.Util;

namespace XIVLauncher.Services
{
    public enum DialogButtons
    {
        OK,
        OKCancel,
        YesNoCancel,
        YesNo,
    }

    public enum DialogIcon
    {
        None,
        Error,
        Question,
        Warning,
        Information,
    }

    public enum DialogResult
    {
        None,
        OK,
        Cancel,
        Yes,
        No,
    }

    public enum DialogExitOnCloseMode
    {
        DontExitOnClose,
        ExitOnClose,
    }

    public sealed class DialogRequest
    {
        public string Text { get; set; } = string.Empty;
        public string Caption { get; set; } = "XIVLauncherCN";
        public string? Description { get; set; }
        public DialogButtons Buttons { get; set; } = DialogButtons.OK;
        public DialogResult DefaultResult { get; set; } = DialogResult.None;
        public DialogResult CancelResult { get; set; } = DialogResult.None;
        public DialogIcon Icon { get; set; } = DialogIcon.None;
        public string? OkButtonText { get; set; }
        public string? CancelButtonText { get; set; }
        public string? YesButtonText { get; set; }
        public string? NoButtonText { get; set; }
        public bool TopMost { get; set; }
        public bool OverrideTopMostFromParentWindow { get; set; } = true;
        public DialogExitOnCloseMode ExitOnCloseMode { get; set; } = DialogExitOnCloseMode.DontExitOnClose;
        public bool ShowHelpLinks { get; set; }
        public bool ShowDiscordLink { get; set; }
        public bool ShowIntegrityReportLinks { get; set; }
        public bool ShowOfficialLauncher { get; set; }
        public bool ShowNewGitHubIssue { get; set; }
        public float YesCountDownSeconds { get; set; }
        public bool ShowInNewThread { get; set; }
    }

    public sealed class DialogBuilder
    {
        private readonly DialogRequest _request = new();

        public static string ErrorExplanation => Loc.Localize("ErrorExplanation",
            "An error in XIVLauncher occurred. Please consult the FAQ. If this issue persists, please report\r\nit on GitHub by clicking the button below, describing the issue and copying the text in the box.");

        public DialogBuilder() { }

        public DialogBuilder WithText(string text)
        {
            _request.Text = text;
            return this;
        }

        public DialogBuilder WithTextFormatted(string format, params object[] args)
        {
            _request.Text = string.Format(format, args);
            return this;
        }

        public DialogBuilder WithAppendText(string text)
        {
            _request.Text = (_request.Text ?? string.Empty) + text;
            return this;
        }

        public DialogBuilder WithAppendTextFormatted(string format, params object[] args)
        {
            _request.Text = (_request.Text ?? string.Empty) + string.Format(format, args);
            return this;
        }

        public DialogBuilder WithCaption(string caption)
        {
            _request.Caption = caption;
            return this;
        }

        public DialogBuilder WithDescription(string? description)
        {
            _request.Description = description;
            return this;
        }

        public DialogBuilder WithAppendDescription(string description)
        {
            _request.Description = (_request.Description ?? string.Empty) + description;
            return this;
        }

        public DialogBuilder WithButtons(DialogButtons buttons)
        {
            _request.Buttons = buttons;
            return this;
        }

        public DialogBuilder WithDefaultResult(DialogResult result)
        {
            _request.DefaultResult = result;
            return this;
        }

        public DialogBuilder WithCancelResult(DialogResult result)
        {
            _request.CancelResult = result;
            return this;
        }

        public DialogBuilder WithIcon(DialogIcon icon)
        {
            _request.Icon = icon;
            return this;
        }

        public DialogBuilder WithImage(DialogIcon icon) => WithIcon(icon);

        public DialogBuilder WithTopMost(bool topMost = true)
        {
            _request.TopMost = topMost;
            return this;
        }

        public DialogBuilder WithOverrideTopMostFromParentWindow(bool overrideTopMost = true)
        {
            _request.OverrideTopMostFromParentWindow = overrideTopMost;
            return this;
        }

        public DialogBuilder WithExitOnClose(DialogExitOnCloseMode exitOnCloseMode = DialogExitOnCloseMode.ExitOnClose)
        {
            _request.ExitOnCloseMode = exitOnCloseMode;
            return this;
        }

        public DialogBuilder WithOkButtonText(string? text)
        {
            _request.OkButtonText = text;
            return this;
        }

        public DialogBuilder WithCancelButtonText(string? text)
        {
            _request.CancelButtonText = text;
            return this;
        }

        public DialogBuilder WithYesButtonText(string? text)
        {
            _request.YesButtonText = text;
            return this;
        }

        public DialogBuilder WithNoButtonText(string? text)
        {
            _request.NoButtonText = text;
            return this;
        }

        public DialogBuilder WithShowHelpLinks(bool showHelpLinks = true)
        {
            _request.ShowHelpLinks = showHelpLinks;
            return this;
        }

        public DialogBuilder WithShowDiscordLink(bool showDiscordLink = true)
        {
            _request.ShowDiscordLink = showDiscordLink;
            return this;
        }

        public DialogBuilder WithShowOfficialLauncher(bool showOfficialLauncher = true)
        {
            _request.ShowOfficialLauncher = showOfficialLauncher;
            return this;
        }

        public DialogBuilder WithShowIntegrityReportLink(bool showReportLinks = true)
        {
            _request.ShowIntegrityReportLinks = showReportLinks;
            return this;
        }

        public DialogBuilder WithShowNewGitHubIssue(bool showNewGitHubIssue = true)
        {
            _request.ShowNewGitHubIssue = showNewGitHubIssue;
            return this;
        }

        public DialogBuilder WithYesCountdown(float countDownSeconds)
        {
            _request.YesCountDownSeconds = countDownSeconds;
            return this;
        }

        public DialogBuilder WithShowInNewThread(bool showInNewThread = true)
        {
            _request.ShowInNewThread = showInNewThread;
            return this;
        }

        public DialogBuilder WithExceptionText()
        {
            return WithText(ErrorExplanation);
        }

        public DialogBuilder WithAppendSettingsDescription(string context)
        {
            WithAppendDescription("\n\nVersion: " + AppUtil.GetAssemblyVersion())
                .WithAppendDescription("\nGit Hash: " + AppUtil.GetGitHash())
                .WithAppendDescription("\nContext: " + context)
                .WithAppendDescription("\nOS: " + Environment.OSVersion)
                .WithAppendDescription("\n64bit? " + Environment.Is64BitProcess);

            if (App.Settings != null)
            {
                WithAppendDescription("\nAddons Enabled? " + App.Settings.InGameAddonEnabled)
                    .WithAppendDescription("\nAuto Login Enabled? " + App.Settings.AutologinEnabled)
                    .WithAppendDescription("\nLanguage: " + App.Settings.Language)
                    .WithAppendDescription("\nLauncherLanguage: " + App.Settings.LauncherLanguage)
                    .WithAppendDescription("\nGame path: " + App.Settings.GamePath);
            }

#if DEBUG
            WithAppendDescription("\nDebugging");
#endif

            return this;
        }

        public static DialogBuilder NewFrom(string text) => new DialogBuilder().WithText(text);

        public static DialogBuilder NewFrom(Exception exc, string context, DialogExitOnCloseMode exitOnCloseMode = DialogExitOnCloseMode.DontExitOnClose)
        {
            var builder = new DialogBuilder()
                .WithText(ErrorExplanation)
                .WithExitOnClose(exitOnCloseMode)
                .WithIcon(DialogIcon.Error)
                .WithShowHelpLinks(true)
                .WithShowDiscordLink(true)
                .WithShowNewGitHubIssue(true)
                .WithAppendDescription(exc.ToString())
                .WithAppendSettingsDescription(context);

            if (exitOnCloseMode == DialogExitOnCloseMode.ExitOnClose)
            {
                builder.WithButtons(DialogButtons.YesNo)
                    .WithYesButtonText(Loc.Localize("Restart", "_Restart"))
                    .WithNoButtonText(Loc.Localize("Exit", "_Exit"));
            }

            if (App.Settings != null)
                App.Settings.AutologinEnabled = false;

            return builder;
        }

        public static DialogBuilder NewFromUnexpectedException(Exception exc, string context, DialogExitOnCloseMode exitOnCloseMode = DialogExitOnCloseMode.DontExitOnClose)
        {
            return NewFrom(exc, context, exitOnCloseMode)
                .WithAppendTextFormatted(
                    Loc.Localize("UnexpectedErrorSummary", "Unexpected error has occurred. ({0})"),
                    exc.Message)
                .WithAppendText("\n")
                .WithAppendText(Loc.Localize("UnexpectedErrorActionable", "Please report this error."));
        }

        public DialogRequest Build() => _request;

        public DialogResult Show(IDialogService? dialogService = null)
        {
            return (dialogService ?? AppServices.Dialog).Show(_request);
        }

        public Task<DialogResult> ShowAsync(IDialogService? dialogService = null)
        {
            return (dialogService ?? AppServices.Dialog).ShowAsync(_request);
        }
    }

    public interface IDialogService
    {
        DialogResult Show(DialogRequest request);

        Task<DialogResult> ShowAsync(DialogRequest request);

        DialogResult Show(
            string text,
            string caption,
            DialogButtons buttons = DialogButtons.OK,
            DialogIcon icon = DialogIcon.None,
            bool showHelpLinks = true,
            bool showDiscordLink = true,
            bool showReportLinks = false,
            bool showOfficialLauncher = false);

        Task<DialogResult> ShowAsync(
            string text,
            string caption,
            DialogButtons buttons = DialogButtons.OK,
            DialogIcon icon = DialogIcon.None,
            bool showHelpLinks = true,
            bool showDiscordLink = true,
            bool showReportLinks = false,
            bool showOfficialLauncher = false);

        bool AssertOrShowError(bool condition, string context, bool fatal = false);
    }
}
