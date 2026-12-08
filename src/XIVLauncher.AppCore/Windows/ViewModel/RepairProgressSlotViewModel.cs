namespace XIVLauncher.Windows.ViewModel
{
    public class RepairProgressSlotViewModel : ViewModelBase
    {
        private string _infoText = string.Empty;
        private double _progressValue;
        private bool _isIndeterminate;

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
    }
}
