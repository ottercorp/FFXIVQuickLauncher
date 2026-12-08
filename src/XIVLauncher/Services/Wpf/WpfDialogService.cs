#nullable enable

using System;
using System.Threading.Tasks;
using System.Windows;
using XIVLauncher.Windows;

namespace XIVLauncher.Services.Wpf
{
    public sealed class WpfDialogService : IDialogService
    {
        private readonly IUiDispatcher _dispatcher;
        private readonly Func<Window?> _mainWindowProvider;

        public WpfDialogService(IUiDispatcher dispatcher, Func<Window?> mainWindowProvider)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _mainWindowProvider = mainWindowProvider ?? throw new ArgumentNullException(nameof(mainWindowProvider));
        }

        public DialogResult Show(DialogRequest request)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            var builder = BuildCustomMessageBox(request);
            var wpfResult = request.ShowInNewThread ? builder.ShowInNewThread() : builder.Show();
            return MapResult(wpfResult);
        }

        public Task<DialogResult> ShowAsync(DialogRequest request)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            if (request.ShowInNewThread)
                return Task.Run(() => Show(request));

            if (_dispatcher.CheckAccess())
                return Task.FromResult(Show(request));

            return _dispatcher.InvokeAsync(() => Show(request));
        }

        public DialogResult Show(
            string text,
            string caption,
            DialogButtons buttons = DialogButtons.OK,
            DialogIcon icon = DialogIcon.None,
            bool showHelpLinks = true,
            bool showDiscordLink = true,
            bool showReportLinks = false,
            bool showOfficialLauncher = false)
        {
            var request = new DialogRequest
            {
                Text = text,
                Caption = caption,
                Buttons = buttons,
                Icon = icon,
                ShowHelpLinks = showHelpLinks,
                ShowDiscordLink = showDiscordLink,
                ShowIntegrityReportLinks = showReportLinks,
                ShowOfficialLauncher = showOfficialLauncher,
            };

            return Show(request);
        }

        public Task<DialogResult> ShowAsync(
            string text,
            string caption,
            DialogButtons buttons = DialogButtons.OK,
            DialogIcon icon = DialogIcon.None,
            bool showHelpLinks = true,
            bool showDiscordLink = true,
            bool showReportLinks = false,
            bool showOfficialLauncher = false)
        {
            var request = new DialogRequest
            {
                Text = text,
                Caption = caption,
                Buttons = buttons,
                Icon = icon,
                ShowHelpLinks = showHelpLinks,
                ShowDiscordLink = showDiscordLink,
                ShowIntegrityReportLinks = showReportLinks,
                ShowOfficialLauncher = showOfficialLauncher,
            };

            return ShowAsync(request);
        }

        public bool AssertOrShowError(bool condition, string context, bool fatal = false)
        {
            return CustomMessageBox.AssertOrShowError(condition, context, fatal, _mainWindowProvider());
        }

        private CustomMessageBox.Builder BuildCustomMessageBox(DialogRequest request)
        {
            var builder = new CustomMessageBox.Builder()
                .WithText(request.Text)
                .WithCaption(request.Caption)
                .WithButtons(MapButtons(request.Buttons))
                .WithImage(MapIcon(request.Icon))
                .WithTopMost(request.TopMost)
                .WithExitOnClose(MapExitOnCloseMode(request.ExitOnCloseMode))
                .WithShowHelpLinks(request.ShowHelpLinks)
                .WithShowDiscordLink(request.ShowDiscordLink)
                .WithShowOfficialLauncher(request.ShowOfficialLauncher)
                .WithShowIntegrityReportLink(request.ShowIntegrityReportLinks)
                .WithShowNewGitHubIssue(request.ShowNewGitHubIssue);

            if (request.Description != null)
                builder.WithDescription(request.Description);

            if (request.DefaultResult != DialogResult.None)
                builder.WithDefaultResult(MapResult(request.DefaultResult));

            if (request.CancelResult != DialogResult.None)
                builder.WithCancelResult(MapResult(request.CancelResult));

            if (request.OkButtonText != null)
                builder.WithOkButtonText(request.OkButtonText);

            if (request.CancelButtonText != null)
                builder.WithCancelButtonText(request.CancelButtonText);

            if (request.YesButtonText != null)
                builder.WithYesButtonText(request.YesButtonText);

            if (request.NoButtonText != null)
                builder.WithNoButtonText(request.NoButtonText);

            if (request.YesCountDownSeconds > 0)
                builder.WithYesCountdown(request.YesCountDownSeconds);

            var parent = _mainWindowProvider();
            if (parent != null)
                builder.WithParentWindow(parent, request.OverrideTopMostFromParentWindow);

            return builder;
        }

        private static MessageBoxButton MapButtons(DialogButtons buttons) => buttons switch
        {
            DialogButtons.OK => MessageBoxButton.OK,
            DialogButtons.OKCancel => MessageBoxButton.OKCancel,
            DialogButtons.YesNoCancel => MessageBoxButton.YesNoCancel,
            DialogButtons.YesNo => MessageBoxButton.YesNo,
            _ => throw new ArgumentOutOfRangeException(nameof(buttons), buttons, null),
        };

        private static MessageBoxImage MapIcon(DialogIcon icon) => icon switch
        {
            DialogIcon.None => MessageBoxImage.None,
            DialogIcon.Error => MessageBoxImage.Error,
            DialogIcon.Question => MessageBoxImage.Question,
            DialogIcon.Warning => MessageBoxImage.Warning,
            DialogIcon.Information => MessageBoxImage.Information,
            _ => throw new ArgumentOutOfRangeException(nameof(icon), icon, null),
        };

        private static MessageBoxResult MapResult(DialogResult result) => result switch
        {
            DialogResult.None => MessageBoxResult.None,
            DialogResult.OK => MessageBoxResult.OK,
            DialogResult.Cancel => MessageBoxResult.Cancel,
            DialogResult.Yes => MessageBoxResult.Yes,
            DialogResult.No => MessageBoxResult.No,
            _ => throw new ArgumentOutOfRangeException(nameof(result), result, null),
        };

        private static DialogResult MapResult(MessageBoxResult result) => result switch
        {
            MessageBoxResult.None => DialogResult.None,
            MessageBoxResult.OK => DialogResult.OK,
            MessageBoxResult.Cancel => DialogResult.Cancel,
            MessageBoxResult.Yes => DialogResult.Yes,
            MessageBoxResult.No => DialogResult.No,
            _ => DialogResult.None,
        };

        private static CustomMessageBox.ExitOnCloseModes MapExitOnCloseMode(DialogExitOnCloseMode mode) => mode switch
        {
            DialogExitOnCloseMode.DontExitOnClose => CustomMessageBox.ExitOnCloseModes.DontExitOnClose,
            DialogExitOnCloseMode.ExitOnClose => CustomMessageBox.ExitOnCloseModes.ExitOnClose,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
    }
}
