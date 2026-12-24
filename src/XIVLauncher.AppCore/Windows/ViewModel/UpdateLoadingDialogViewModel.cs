using CheapLoc;

namespace XIVLauncher.Windows.ViewModel
{
    public class UpdateLoadingDialogViewModel : ViewModelBase
    {
        public UpdateLoadingDialogViewModel()
        {
            SetupLoc();
        }

        public void SetupLoc()
        {
            UpdateCheckLoc = Loc.Localize("UpdateCheckMsg", "Checking for updates...");
            AutoLoginHintLoc = Loc.Localize("AutoLoginHint", "Hold the shift key to change settings!");
            ResetUidCacheHintLoc = Loc.Localize("ResetUidCacheHint", "Hold the control key to reset UID cache!");
        }

        private string _updateCheckLoc;
        public string UpdateCheckLoc
        {
            get => _updateCheckLoc;
            set => SetProperty(ref _updateCheckLoc, value);
        }
        public string AutoLoginHintLoc { get; private set; }
        public string ResetUidCacheHintLoc { get; private set; }
    }
}
