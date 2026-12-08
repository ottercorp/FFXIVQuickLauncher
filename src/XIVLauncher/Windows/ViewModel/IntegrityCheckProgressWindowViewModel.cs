using CheapLoc;

namespace XIVLauncher.Windows.ViewModel
{
    class IntegrityCheckProgressWindowViewModel : ViewModelBase
    {
        public IntegrityCheckProgressWindowViewModel()
        {
            SetupLoc();
        }

        private void SetupLoc()
        {
            IntegrityCheckRunningLoc = Loc.Localize("IntegrityCheckRunning", "Running integrity check...");
        }

        public string IntegrityCheckRunningLoc { get; private set; }
    }
}
