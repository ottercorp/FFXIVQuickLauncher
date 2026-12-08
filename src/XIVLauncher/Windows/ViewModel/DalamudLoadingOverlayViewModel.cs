using System;
using System.Timers;
using CheapLoc;
using XIVLauncher.Common.PlatformAbstractions;
using XIVLauncher.Common.Util;
using Timer = System.Timers.Timer;

namespace XIVLauncher.Windows.ViewModel
{
    public enum DalamudOverlayState
    {
        Updating,
        Unavailable,
    }

    public class DalamudLoadingOverlayViewModel : ViewModelBase, IDisposable
    {
        private const double UnavailableAutoCloseDelayMs = 15000;

        private readonly object _timerLock = new();
        private Timer _autoCloseTimer;
        private IDalamudLoadingOverlay.DalamudUpdateStep _currentStep;
        private volatile bool _disposed;

        private string _progressText = string.Empty;
        private string _percentageText = string.Empty;
        private double _progressValue;
        private bool _isIndeterminate = true;
        private bool _isProgressVisible = true;
        private DalamudOverlayState _overlayState = DalamudOverlayState.Updating;

        public DalamudLoadingOverlayViewModel()
        {
            SetupLoc();
        }

        public event EventHandler RequestShow;
        public event EventHandler RequestHide;
        public event EventHandler RequestClose;

        public void SetupLoc()
        {
            DalamudUpdateLoc = Loc.Localize("DalamudUpdate", "Updating Dalamud...");
            DalamudUpdateDalamudLoc = Loc.Localize("DalamudUpdateDalamud", "Updating core...");
            DalamudUpdateAssetsLoc = Loc.Localize("DalamudUpdateAssets", "Updating assets...");
            DalamudUpdateRuntimeLoc = Loc.Localize("DalamudUpdateRuntime", "Updating runtime...");
            DalamudNowStartingLoc = Loc.Localize("DalamudNowStarting", "Starting...");
            DalamudUnavailableLoc = Loc.Localize("DalamudUnavailable",
                "Plugins are currently unavailable\ndue to a game update.");
        }

        public string DalamudUpdateLoc { get; private set; }
        public string DalamudUpdateDalamudLoc { get; private set; }
        public string DalamudUpdateAssetsLoc { get; private set; }
        public string DalamudUpdateRuntimeLoc { get; private set; }
        public string DalamudNowStartingLoc { get; private set; }
        public string DalamudUnavailableLoc { get; private set; }

        public string ProgressText
        {
            get => _progressText;
            private set => SetProperty(ref _progressText, value);
        }

        public string PercentageText
        {
            get => _percentageText;
            private set => SetProperty(ref _percentageText, value);
        }

        public double ProgressValue
        {
            get => _progressValue;
            private set => SetProperty(ref _progressValue, value);
        }

        public bool IsIndeterminate
        {
            get => _isIndeterminate;
            private set => SetProperty(ref _isIndeterminate, value);
        }

        public bool IsProgressVisible
        {
            get => _isProgressVisible;
            private set => SetProperty(ref _isProgressVisible, value);
        }

        public DalamudOverlayState OverlayState
        {
            get => _overlayState;
            private set => SetProperty(ref _overlayState, value);
        }

        public void SetStep(IDalamudLoadingOverlay.DalamudUpdateStep step)
        {
            _currentStep = step;

            switch (step)
            {
                case IDalamudLoadingOverlay.DalamudUpdateStep.Dalamud:
                    ProgressText = DalamudUpdateDalamudLoc;
                    OverlayState = DalamudOverlayState.Updating;
                    IsProgressVisible = true;
                    break;

                case IDalamudLoadingOverlay.DalamudUpdateStep.Assets:
                    ProgressText = DalamudUpdateAssetsLoc;
                    OverlayState = DalamudOverlayState.Updating;
                    IsProgressVisible = true;
                    break;

                case IDalamudLoadingOverlay.DalamudUpdateStep.Runtime:
                    ProgressText = DalamudUpdateRuntimeLoc;
                    OverlayState = DalamudOverlayState.Updating;
                    IsProgressVisible = true;
                    break;

                case IDalamudLoadingOverlay.DalamudUpdateStep.Starting:
                    ProgressText = DalamudNowStartingLoc;
                    OverlayState = DalamudOverlayState.Updating;
                    IsProgressVisible = true;
                    break;

                case IDalamudLoadingOverlay.DalamudUpdateStep.Unavailable:
                    ProgressText = DalamudUnavailableLoc;
                    OverlayState = DalamudOverlayState.Unavailable;
                    IsProgressVisible = false;
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(step), step, null);
            }
        }

        public void ReportProgress(long? size, long downloaded, double? progress)
        {
            if (progress == null || size == null)
            {
                IsIndeterminate = true;
                PercentageText = string.Empty;
            }
            else
            {
                IsIndeterminate = false;
                ProgressValue = progress.Value;
                PercentageText = $"{progress.Value:0}% ({ApiHelpers.BytesToString(downloaded)}/{ApiHelpers.BytesToString(size.Value)})";
            }
        }

        public void SetVisible()
        {
            if (_disposed)
                return;

            if (_currentStep == IDalamudLoadingOverlay.DalamudUpdateStep.Unavailable)
                StartAutoCloseTimer();
            else
                StopAutoCloseTimer();

            RequestShow?.Invoke(this, EventArgs.Empty);
        }

        public void SetInvisible()
        {
            if (_disposed)
                return;

            StopAutoCloseTimer();
            RequestHide?.Invoke(this, EventArgs.Empty);
        }

        private void StartAutoCloseTimer()
        {
            lock (_timerLock)
            {
                StopAutoCloseTimerUnlocked();

                if (_disposed)
                    return;

                _autoCloseTimer = new Timer(UnavailableAutoCloseDelayMs) { AutoReset = false };
                _autoCloseTimer.Elapsed += AutoCloseTimerOnElapsed;
                _autoCloseTimer.Start();
            }
        }

        private void AutoCloseTimerOnElapsed(object sender, ElapsedEventArgs e)
        {
            StopAutoCloseTimer();

            if (!_disposed)
                RequestClose?.Invoke(this, EventArgs.Empty);
        }

        private void StopAutoCloseTimer()
        {
            lock (_timerLock)
            {
                StopAutoCloseTimerUnlocked();
            }
        }

        private void StopAutoCloseTimerUnlocked()
        {
            if (_autoCloseTimer == null)
                return;

            _autoCloseTimer.Stop();
            _autoCloseTimer.Elapsed -= AutoCloseTimerOnElapsed;
            _autoCloseTimer.Dispose();
            _autoCloseTimer = null;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            StopAutoCloseTimer();
        }
    }
}
