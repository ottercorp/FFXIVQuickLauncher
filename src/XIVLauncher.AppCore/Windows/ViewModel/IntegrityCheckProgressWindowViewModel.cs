using CheapLoc;
using XIVLauncher.Common.Game;
using XIVLauncher.Services;

namespace XIVLauncher.Windows.ViewModel
{
    public class IntegrityCheckProgressWindowViewModel : ViewModelBase
    {
        private readonly IUiDispatcher _dispatcherOverride;
        private string _infoText = string.Empty;

        public IntegrityCheckProgressWindowViewModel(IUiDispatcher dispatcher = null)
        {
            _dispatcherOverride = dispatcher;
            SetupLoc();
        }

        public string InfoText
        {
            get => _infoText;
            set => SetProperty(ref _infoText, value);
        }

        public void UpdateProgress(IntegrityCheck.IntegrityCheckProgress progress)
        {
            var text = progress != null ? $"{progress.CurrentFile}" : string.Empty;
            var dispatcher = _dispatcherOverride ?? (AppServices.IsInitialized ? AppServices.Dispatcher : null);
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.Invoke(() => InfoText = text);
                return;
            }

            InfoText = text;
        }

        private void SetupLoc()
        {
            IntegrityCheckRunningLoc = Loc.Localize("IntegrityCheckRunning", "Running integrity check...");
        }

        public string IntegrityCheckRunningLoc { get; private set; }
    }
}
