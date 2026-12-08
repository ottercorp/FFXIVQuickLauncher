using System;
using CheapLoc;
using CommunityToolkit.Mvvm.Input;
using XIVLauncher.Common.Addon.Implementations;

namespace XIVLauncher.Windows.ViewModel
{
    public class GenericAddonSetupWindowViewModel : ViewModelBase
    {
        private string _path;
        private string _commandLine;
        private bool _runAsAdmin;
        private bool _runOnClose;
        private bool _killAfterClose;

        public event EventHandler RequestClose;

        public GenericAddonSetupWindowViewModel(GenericAddon addon = null)
        {
            SetupLoc();

            if (addon != null)
            {
                Path = addon.Path;
                CommandLine = addon.CommandLine;
                RunAsAdmin = addon.RunAsAdmin;
                RunOnClose = addon.RunOnClose;
                KillAfterClose = addon.KillAfterClose;
            }

            SaveCommand = new RelayCommand(Save);
            CancelCommand = new RelayCommand(Cancel);
        }

        public IRelayCommand SaveCommand { get; }
        public IRelayCommand CancelCommand { get; }

        public GenericAddon Result { get; private set; }

        public string Path
        {
            get => _path;
            set => SetProperty(ref _path, value);
        }

        public string CommandLine
        {
            get => _commandLine;
            set => SetProperty(ref _commandLine, value);
        }

        public bool RunAsAdmin
        {
            get => _runAsAdmin;
            set
            {
                if (SetProperty(ref _runAsAdmin, value))
                {
                    OnPropertyChanged(nameof(IsKillAfterCloseEnabled));
                    if (value)
                        KillAfterClose = false;
                }
            }
        }

        public bool RunOnClose
        {
            get => _runOnClose;
            set => SetProperty(ref _runOnClose, value);
        }

        public bool KillAfterClose
        {
            get => _killAfterClose;
            set => SetProperty(ref _killAfterClose, value);
        }

        public bool IsKillAfterCloseEnabled => !RunAsAdmin;

        private void Save()
        {
            if (string.IsNullOrWhiteSpace(Path))
            {
                Result = null;
                RequestClose?.Invoke(this, EventArgs.Empty);
                return;
            }

            Result = new GenericAddon
            {
                Path = Path,
                CommandLine = CommandLine,
                RunAsAdmin = RunAsAdmin,
                RunOnClose = RunOnClose,
                KillAfterClose = KillAfterClose,
            };

            RequestClose?.Invoke(this, EventArgs.Empty);
        }

        private void Cancel()
        {
            Result = null;
            RequestClose?.Invoke(this, EventArgs.Empty);
        }

        private void SetupLoc()
        {
            GenericAddonSetupTitleLoc = Loc.Localize("GenericAddonSetupTitle", "Configure Auto-Start");
            GenericAddonSetupDescriptionLoc = Loc.Localize("GenericAddonSetupDescription",
                "Please select the application that should be started, any additional parameters and\r\nif it should be ran as admin.");
            CommandLineParametersLoc = Loc.Localize("CommandLineParameters", "Command line parameters");
            RunAsAdminLoc = Loc.Localize("RunAsAdminLoc", "Run as admin");
            RunOnCloseLoc = Loc.Localize("RunOnCloseLoc", "Run on game close");
            KillAfterCloseLoc = Loc.Localize("KillAfterCloseLoc", "Kill after game closes");
            OkLoc = Loc.Localize("OK", "OK");
        }

        public string GenericAddonSetupTitleLoc { get; private set; }
        public string GenericAddonSetupDescriptionLoc { get; private set; }
        public string CommandLineParametersLoc { get; private set; }
        public string RunAsAdminLoc { get; private set; }
        public string RunOnCloseLoc { get; private set; }
        public string KillAfterCloseLoc { get; private set; }
        public string OkLoc { get; private set; }
    }
}
