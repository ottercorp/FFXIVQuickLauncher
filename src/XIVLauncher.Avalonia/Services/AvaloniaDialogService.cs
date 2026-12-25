#nullable enable

using System;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Controls;
using CheapLoc;
using Serilog;
using XIVLauncher.Avalonia.Views;
using XIVLauncher.Avalonia.Views.Modern.Dialogs;
using XIVLauncher.Services;
using XIVLauncher.Windows.ViewModel;

namespace XIVLauncher.Avalonia.Services
{
    public sealed class AvaloniaDialogService : IDialogService
    {
        private readonly IUiDispatcher _dispatcher;
        private readonly Func<Window?> _windowProvider;

        public AvaloniaDialogService(IUiDispatcher dispatcher, Func<Window?> windowProvider)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _windowProvider = windowProvider ?? throw new ArgumentNullException(nameof(windowProvider));
        }

        public DialogResult Show(DialogRequest request)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            var result = AvaloniaDispatcherBridge.RunSyncOnUiThread(() => ShowDialogCoreAsync(request));
            HandleExitOnClose(request, result);
            return result;
        }

        public async Task<DialogResult> ShowAsync(DialogRequest request)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            var result = await _dispatcher.InvokeAsync(() => ShowDialogCoreAsync(request)).ConfigureAwait(false);
            HandleExitOnClose(request, result);
            return result;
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
            return Show(CreateRequest(
                text,
                caption,
                buttons,
                icon,
                showHelpLinks,
                showDiscordLink,
                showReportLinks,
                showOfficialLauncher));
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
            return ShowAsync(CreateRequest(
                text,
                caption,
                buttons,
                icon,
                showHelpLinks,
                showDiscordLink,
                showReportLinks,
                showOfficialLauncher));
        }

        public bool AssertOrShowError(bool condition, string context, bool fatal = false)
        {
            if (condition)
                return false;

            try
            {
                throw new InvalidOperationException("Assertion failure.");
            }
            catch (Exception e)
            {
                DialogBuilder
                    .NewFrom(e, context, fatal ? DialogExitOnCloseMode.ExitOnClose : DialogExitOnCloseMode.DontExitOnClose)
                    .WithAppendText("\n\n")
                    .WithAppendText(Loc.Localize("ErrorAssertionFailed", "Something that cannot happen happened."))
                    .Show(this);
            }

            return true;
        }

        private async Task<DialogResult> ShowDialogCoreAsync(DialogRequest request)
        {
            var viewModel = new CustomMessageBoxViewModel(request);
            var owner = _windowProvider();

            // 现代模式且主窗口可见时，直接在主窗口内以毛玻璃模态浮层呈现，彻底融入现代壁纸与动效体系；
            // 主窗口尚未显示、已最小化或独立启动阶段自动回退为同款设计的独立现代弹窗。
            if (ModernWindowTheme.IsModernActive()
                && owner is MainWindow mainWindow
                && mainWindow.CanHostModernOverlayDialog)
            {
                return await mainWindow.ShowModernOverlayDialogAsync(viewModel).ConfigureAwait(true);
            }

            Window window = ModernWindowTheme.IsModernActive()
                ? new ModernMessageBoxWindow(viewModel)
                : new CustomMessageBoxWindow(viewModel);

            var hasVisibleOwner = owner != null && owner.IsVisible;

            window.Topmost = request.OverrideTopMostFromParentWindow
                ? owner?.Topmost ?? request.TopMost
                : request.TopMost;

            if (hasVisibleOwner && owner != null)
            {
                window.ShowInTaskbar = false;
                var dialogResult = await window.ShowDialog<DialogResult>(owner).ConfigureAwait(true);
                return dialogResult != DialogResult.None ? dialogResult : viewModel.Result;
            }

            window.ShowInTaskbar = true;

            var tcs = new TaskCompletionSource<DialogResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnClosed(object? sender, EventArgs e)
            {
                window.Closed -= OnClosed;
                tcs.TrySetResult(viewModel.Result);
            }

            window.Closed += OnClosed;
            window.Show();
            return await tcs.Task.ConfigureAwait(true);
        }

        private static DialogRequest CreateRequest(
            string text,
            string caption,
            DialogButtons buttons,
            DialogIcon icon,
            bool showHelpLinks,
            bool showDiscordLink,
            bool showReportLinks,
            bool showOfficialLauncher)
        {
            return new DialogRequest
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
        }

        private static void HandleExitOnClose(DialogRequest request, DialogResult result)
        {
            if (request.ExitOnCloseMode != DialogExitOnCloseMode.ExitOnClose)
                return;

            if (result == DialogResult.Yes)
            {
                var executablePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrEmpty(executablePath))
                {
                    var args = string.Join(" ", Environment.GetCommandLineArgs().Skip(1).Select(x => EncodeParameterArgument(x)));
                    Process.Start(executablePath, args);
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
