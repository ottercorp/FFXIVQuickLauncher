using CheapLoc;

namespace XIVLauncher.Windows.ViewModel
{
    class DalamudLoadingOverlayViewModel : ViewModelBase
    {
        public DalamudLoadingOverlayViewModel()
        {
            SetupLoc();
        }

        public void SetupLoc()
        {
            DalamudUpdateLoc = Loc.Localize("DalamudUpdate", "Updating Dalamud...");
        }

        public string DalamudUpdateLoc { get; private set; }
    }
}