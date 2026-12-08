using System;
using System.Diagnostics;
using System.Linq;
using System.Media;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using CheapLoc;
using Serilog;
using XIVLauncher.Common.Util;
using XIVLauncher.Services;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Windows
{
    /// <summary>
    /// Interaction logic for CustomMessageBox.xaml
    /// </summary>
    public partial class CustomMessageBox : Window
    {
        private readonly CustomMessageBoxViewModel _viewModel;

        public CustomMessageBoxViewModel ViewModel => _viewModel;

        public static string ErrorExplanation = Loc.Localize("ErrorExplanation",
            "An error in XIVLauncher occurred. Please consult the FAQ. If this issue persists, please report\r\nit on GitHub by clicking the button below, describing the issue and copying the text in the box.");

        public CustomMessageBox(CustomMessageBoxViewModel viewModel)
        {
            _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));

            InitializeComponent();

            DataContext = _viewModel;
            _viewModel.RequestClose += OnViewModelRequestClose;
            Loaded += OnLoaded;

            PlayIconSound(_viewModel.Icon);
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_viewModel.IsButton1Default && _viewModel.IsButton1Visible)
                Button1.Focus();
            else if (_viewModel.IsButton2Default && _viewModel.IsButton2Visible)
                Button2.Focus();
            else if (_viewModel.IsButton3Default && _viewModel.IsButton3Visible)
                Button3.Focus();
        }

        private void OnViewModelRequestClose(object sender, EventArgs e)
        {
            Close();
        }

        protected override void OnClosed(EventArgs e)
        {
            Loaded -= OnLoaded;
            _viewModel.RequestClose -= OnViewModelRequestClose;
            _viewModel.Dispose();

            base.OnClosed(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
                Close();

            base.OnKeyDown(e);
        }

        private void CustomMessageBox_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed && e.Source != DescriptionTextBox)
                DragMove();
        }

        private static void PlayIconSound(DialogIcon icon)
        {
            switch (icon)
            {
                case DialogIcon.None:
                    break;
                case DialogIcon.Error:
                    SystemSounds.Hand.Play();
                    break;
                case DialogIcon.Question:
                    SystemSounds.Question.Play();
                    break;
                case DialogIcon.Warning:
                    SystemSounds.Exclamation.Play();
                    break;
                case DialogIcon.Information:
                    SystemSounds.Asterisk.Play();
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(icon), icon, null);
            }
        }

        public enum ExitOnCloseModes
        {
            DontExitOnClose,
            ExitOnClose,
        }

        public class Builder
        {
            internal string Text;
            internal string Caption = "XIVLauncherCN";
            internal string Description;
            internal MessageBoxButton Buttons = MessageBoxButton.OK;
            internal MessageBoxResult DefaultResult = MessageBoxResult.None;  // On enter
            internal MessageBoxResult CancelResult = MessageBoxResult.None;  // On escape
            internal MessageBoxImage Image = MessageBoxImage.None;
            internal string OkButtonText;
            internal string CancelButtonText;
            internal string YesButtonText;
            internal string NoButtonText;
            internal bool TopMost = false;
            internal ExitOnCloseModes ExitOnCloseMode = ExitOnCloseModes.DontExitOnClose;
            internal bool ShowHelpLinks = false;
            internal bool ShowDiscordLink = false;
            internal bool ShowIntegrityReportLinks = false;
            internal bool ShowOfficialLauncher = false;
            internal bool ShowNewGitHubIssue = false;
            internal Window ParentWindow = null;
            internal bool OverrideTopMostFromParentWindow = true;
            internal float YesCountDownSeconds = 0;

            public Builder() { }
            public Builder WithText(string text) { Text = text; return this; }
            public Builder WithTextFormatted(string format, params object[] args) { Text = string.Format(format, args); return this; }
            public Builder WithAppendText(string text) { Text = (Text ?? "") + text; return this; }
            public Builder WithAppendTextFormatted(string format, params object[] args) { Text = (Text ?? "") + string.Format(format, args); return this; }
            public Builder WithCaption(string caption) { Caption = caption; return this; }
            public Builder WithDescription(string description) { Description = description; return this; }
            public Builder WithAppendDescription(string description) { Description = (Description ?? "") + description; return this; }
            public Builder WithButtons(MessageBoxButton buttons) { Buttons = buttons; return this; }
            public Builder WithDefaultResult(MessageBoxResult result) { DefaultResult = result; return this; }
            public Builder WithCancelResult(MessageBoxResult result) { CancelResult = result; return this; }
            public Builder WithImage(MessageBoxImage image) { Image = image; return this; }
            public Builder WithTopMost(bool topMost = true) { TopMost = topMost; return this; }
            public Builder WithExitOnClose(ExitOnCloseModes exitOnCloseMode = ExitOnCloseModes.ExitOnClose) { ExitOnCloseMode = exitOnCloseMode; return this; }
            public Builder WithOkButtonText(string text) { OkButtonText = text; return this; }
            public Builder WithCancelButtonText(string text) { CancelButtonText = text; return this; }
            public Builder WithYesButtonText(string text) { YesButtonText = text; return this; }
            public Builder WithNoButtonText(string text) { NoButtonText = text; return this; }
            public Builder WithShowHelpLinks(bool showHelpLinks = true) { ShowHelpLinks = showHelpLinks; return this; }
            public Builder WithShowDiscordLink(bool showDiscordLink = true) { ShowDiscordLink = showDiscordLink; return this; }
            public Builder WithShowOfficialLauncher(bool showOfficialLauncher = true) { ShowOfficialLauncher = showOfficialLauncher; return this; }
            public Builder WithShowIntegrityReportLink(bool showReportLinks = true) { ShowIntegrityReportLinks = showReportLinks; return this; }
            public Builder WithShowNewGitHubIssue(bool showNewGitHubIssue = true) { ShowNewGitHubIssue = showNewGitHubIssue; return this; }
            public Builder WithParentWindow(Window window) { ParentWindow = window; return this; }
            public Builder WithParentWindow(Window window, bool overrideTopMost) { ParentWindow = window; OverrideTopMostFromParentWindow = overrideTopMost; return this; }

            public Builder WithExceptionText()
            {
                return this.WithText(Loc.Localize("ErrorExplanation",
                    "An error in XIVLauncher occurred. Please consult the FAQ. If this issue persists, please report\r\nit on GitHub by clicking the button below, describing the issue and copying the text in the box."));
            }

            public Builder WithAppendSettingsDescription(string context)
            {
                this.WithAppendDescription("\n\nVersion: " + AppUtil.GetAssemblyVersion())
                    .WithAppendDescription("\nGit Hash: " + AppUtil.GetGitHash())
                    .WithAppendDescription("\nContext: " + context)
                    .WithAppendDescription("\nOS: " + Environment.OSVersion)
                    .WithAppendDescription("\n64bit? " + Environment.Is64BitProcess);
                if (App.Settings != null)
                {
                    this.WithAppendDescription("\nAddons Enabled? " + App.Settings.InGameAddonEnabled)
                        .WithAppendDescription("\nAuto Login Enabled? " + App.Settings.AutologinEnabled)
                        .WithAppendDescription("\nLanguage: " + App.Settings.Language)
                        .WithAppendDescription("\nLauncherLanguage: " + App.Settings.LauncherLanguage)
                        .WithAppendDescription("\nGame path: " + App.Settings.GamePath);
                }

#if DEBUG
                this.WithAppendDescription("\nDebugging");
#endif

                return this;
            }

            public Builder WithYesCountdown(float countDownSeconds) { YesCountDownSeconds = countDownSeconds; return this; }

            public static Builder NewFrom(string text) => new Builder().WithText(text);
            public static Builder NewFrom(Exception exc, string context, ExitOnCloseModes exitOnCloseMode = ExitOnCloseModes.DontExitOnClose)
            {
                var builder = new Builder()
                    .WithText(ErrorExplanation)
                    .WithExitOnClose(exitOnCloseMode)
                    .WithImage(MessageBoxImage.Error)
                    .WithShowHelpLinks(true)
                    .WithShowDiscordLink(true)
                    .WithShowNewGitHubIssue(true)
                    .WithAppendDescription(exc.ToString())
                    .WithAppendSettingsDescription(context);

                if (exitOnCloseMode == ExitOnCloseModes.ExitOnClose)
                {
                    builder.WithButtons(MessageBoxButton.YesNo)
                        .WithYesButtonText(Loc.Localize("Restart", "_Restart"))
                        .WithNoButtonText(Loc.Localize("Exit", "_Exit"));
                }

                // Disable autologin on exception dialogs to prevent repeated crash loops on startup.
                if (App.Settings != null)
                    App.Settings.AutologinEnabled = false;

                return builder;
            }

            public static Builder NewFromUnexpectedException(Exception exc, string context, ExitOnCloseModes exitOnCloseMode = ExitOnCloseModes.DontExitOnClose)
            {
                return NewFrom(exc, context, exitOnCloseMode)
                    .WithAppendTextFormatted(
                        Loc.Localize("UnexpectedErrorSummary",
                            "Unexpected error has occurred. ({0})"),
                        exc.Message)
                    .WithAppendText("\n")
                    .WithAppendText(Loc.Localize("UnexpectedErrorActionable",
                        "Please report this error."));
            }

            public DialogRequest ToDialogRequest()
            {
                return new DialogRequest
                {
                    Text = Text ?? string.Empty,
                    Caption = Caption ?? "XIVLauncherCN",
                    Description = Description,
                    Buttons = MapButtons(Buttons),
                    DefaultResult = MapResult(DefaultResult),
                    CancelResult = MapResult(CancelResult),
                    Icon = MapImage(Image),
                    OkButtonText = OkButtonText,
                    CancelButtonText = CancelButtonText,
                    YesButtonText = YesButtonText,
                    NoButtonText = NoButtonText,
                    TopMost = TopMost,
                    OverrideTopMostFromParentWindow = OverrideTopMostFromParentWindow,
                    ExitOnCloseMode = ExitOnCloseMode == ExitOnCloseModes.ExitOnClose
                        ? DialogExitOnCloseMode.ExitOnClose
                        : DialogExitOnCloseMode.DontExitOnClose,
                    ShowHelpLinks = ShowHelpLinks,
                    ShowDiscordLink = ShowDiscordLink,
                    ShowIntegrityReportLinks = ShowIntegrityReportLinks,
                    ShowOfficialLauncher = ShowOfficialLauncher,
                    ShowNewGitHubIssue = ShowNewGitHubIssue,
                    YesCountDownSeconds = YesCountDownSeconds,
                };
            }

            public MessageBoxResult ShowAssumingDispatcherThread()
            {
                var viewModel = new CustomMessageBoxViewModel(ToDialogRequest());
                var window = new CustomMessageBox(viewModel);

                if (ParentWindow?.IsVisible ?? false)
                {
                    window.Owner = ParentWindow;
                    window.ShowInTaskbar = false;
                }
                else
                {
                    window.ShowInTaskbar = true;
                }

                window.Topmost = OverrideTopMostFromParentWindow ? ParentWindow?.Topmost ?? TopMost : TopMost;

                window.ShowDialog();
                return MapResult(viewModel.Result);
            }

            public MessageBoxResult Show()
            {
                MessageBoxResult result;
                if (ParentWindow != null)
                {
                    if (System.Windows.Threading.Dispatcher.CurrentDispatcher == ParentWindow.Dispatcher)
                        result = ShowAssumingDispatcherThread();
                    else
                        result = ParentWindow.Dispatcher.Invoke(ShowAssumingDispatcherThread);
                }
                else
                {
                    if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
                        result = ShowAssumingDispatcherThread();
                    else
                        result = Application.Current.Dispatcher.Invoke(ShowAssumingDispatcherThread);
                }

                if (ExitOnCloseMode == ExitOnCloseModes.ExitOnClose)
                {
                    if (result == MessageBoxResult.Yes)
                    {
                        var executablePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
                        if (!string.IsNullOrEmpty(executablePath))
                        {
                            Process.Start(executablePath, string.Join(" ", Environment.GetCommandLineArgs().Skip(1).Select(x => EncodeParameterArgument(x))));
                        }
                    }

                    if (AppServices.IsInitialized)
                    {
                        AppServices.Lifetime.Exit(-1);
                    }
                    else
                    {
                        Log.CloseAndFlush();
                        Environment.Exit(-1);
                    }
                }

                return result;
            }
        }

        public static MessageBoxResult Show(string text, string caption, MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.Asterisk, bool showHelpLinks = true, bool showDiscordLink = true, bool showReportLinks = false, bool showOfficialLauncher = false, Window parentWindow = null)
        {
            return new Builder()
                .WithCaption(caption)
                .WithText(text)
                .WithButtons(buttons)
                .WithImage(image)
                .WithShowHelpLinks(showHelpLinks)
                .WithShowDiscordLink(showDiscordLink)
                .WithShowIntegrityReportLink(showReportLinks)
                .WithShowOfficialLauncher(showOfficialLauncher)
                .WithParentWindow(parentWindow)
                .Show();
        }

        public static bool AssertOrShowError(bool condition, string context, bool fatal = false, Window parentWindow = null)
        {
            if (condition)
                return false;

            try
            {
                throw new InvalidOperationException("Assertion failure.");
            }
            catch (Exception e)
            {
                Builder.NewFrom(e, context, fatal ? ExitOnCloseModes.ExitOnClose : ExitOnCloseModes.DontExitOnClose)
                    .WithAppendText("\n\n")
                    .WithAppendText(Loc.Localize("ErrorAssertionFailed",
                        "Something that cannot happen happened."))
                    .WithParentWindow(parentWindow)
                    .Show();
            }

            return true;
        }

        private static DialogButtons MapButtons(MessageBoxButton buttons) => buttons switch
        {
            MessageBoxButton.OK => DialogButtons.OK,
            MessageBoxButton.OKCancel => DialogButtons.OKCancel,
            MessageBoxButton.YesNoCancel => DialogButtons.YesNoCancel,
            MessageBoxButton.YesNo => DialogButtons.YesNo,
            _ => throw new ArgumentOutOfRangeException(nameof(buttons), buttons, null),
        };

        private static DialogIcon MapImage(MessageBoxImage image) => image switch
        {
            MessageBoxImage.None => DialogIcon.None,
            MessageBoxImage.Hand => DialogIcon.Error,
            MessageBoxImage.Question => DialogIcon.Question,
            MessageBoxImage.Exclamation => DialogIcon.Warning,
            MessageBoxImage.Asterisk => DialogIcon.Information,
            _ => throw new ArgumentOutOfRangeException(nameof(image), image, null),
        };

        private static Services.DialogResult MapResult(MessageBoxResult result) => result switch
        {
            MessageBoxResult.None => Services.DialogResult.None,
            MessageBoxResult.OK => Services.DialogResult.OK,
            MessageBoxResult.Cancel => Services.DialogResult.Cancel,
            MessageBoxResult.Yes => Services.DialogResult.Yes,
            MessageBoxResult.No => Services.DialogResult.No,
            _ => throw new ArgumentOutOfRangeException(nameof(result), result, null),
        };

        private static MessageBoxResult MapResult(Services.DialogResult result) => result switch
        {
            Services.DialogResult.None => MessageBoxResult.None,
            Services.DialogResult.OK => MessageBoxResult.OK,
            Services.DialogResult.Cancel => MessageBoxResult.Cancel,
            Services.DialogResult.Yes => MessageBoxResult.Yes,
            Services.DialogResult.No => MessageBoxResult.No,
            _ => MessageBoxResult.None,
        };

        // https://docs.microsoft.com/en-us/archive/blogs/twistylittlepassagesallalike/everyone-quotes-command-line-arguments-the-wrong-way
        private static string EncodeParameterArgument(string argument, bool force = false)
        {
            if (!force && argument.Length > 0 && argument.IndexOfAny(" \t\n\v\"".ToCharArray()) == -1)
                return argument;

            var quoted = new StringBuilder(argument.Length * 2);
            quoted.Append('"');

            var numberBackslashes = 0;

            foreach (var chr in argument)
            {
                switch (chr)
                {
                    case '\\':
                        numberBackslashes++;
                        continue;

                    case '"':
                        quoted.Append('\\', numberBackslashes * 2 + 1);
                        quoted.Append(chr);
                        break;

                    default:
                        quoted.Append('\\', numberBackslashes);
                        quoted.Append(chr);
                        break;
                }
                numberBackslashes = 0;
            }

            quoted.Append('\\', numberBackslashes * 2);
            quoted.Append('"');

            return quoted.ToString();
        }
    }
}
