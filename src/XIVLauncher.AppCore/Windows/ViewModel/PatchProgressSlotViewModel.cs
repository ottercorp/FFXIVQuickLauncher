namespace XIVLauncher.Windows.ViewModel
{
    public enum PatchSlotState
    {
        Idle,
        Downloading,
        Checking,
        Installing,
        Done,
    }

    public class PatchProgressSlotViewModel : ViewModelBase
    {
        private string _infoText = string.Empty;
        private double _progressValue;
        private bool _isIndeterminate;
        private PatchSlotState _state = PatchSlotState.Idle;

        public string InfoText
        {
            get => _infoText;
            set => SetProperty(ref _infoText, value);
        }

        public double ProgressValue
        {
            get => _progressValue;
            set => SetProperty(ref _progressValue, value);
        }

        public bool IsIndeterminate
        {
            get => _isIndeterminate;
            set => SetProperty(ref _isIndeterminate, value);
        }

        public PatchSlotState State
        {
            get => _state;
            set => SetProperty(ref _state, value);
        }
    }
}
