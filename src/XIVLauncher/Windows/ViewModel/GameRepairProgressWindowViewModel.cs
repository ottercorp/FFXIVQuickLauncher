using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Timers;
using CheapLoc;
using CommunityToolkit.Mvvm.Input;
using XIVLauncher.Common.Game.Patch;
using XIVLauncher.Common.Patching.IndexedZiPatch;
using XIVLauncher.Common.Util;
using XIVLauncher.Services;
using Timer = System.Timers.Timer;

namespace XIVLauncher.Windows.ViewModel
{
    public class GameRepairProgressWindowViewModel : ViewModelBase, IDisposable
    {
        private const int MaxInstallProgressSlots = 8;
        private const double MinPollIntervalMs = 50;
        private const double DefaultPollIntervalMs = 100;

        private readonly IUiDispatcher _dispatcher;
        private readonly Dictionary<int, int> _installSlotBySourceIndex = new();
        private readonly List<int> _installSourceIndicesInOrder = new();
        private readonly Timer _timer;

        private PatchVerifier _verify;
        private int _updateQueued;
        private bool _disposed;

        private string _currentStepText = string.Empty;
        private string _statusText = string.Empty;
        private string _speedText = string.Empty;
        private string _estimatedTimeText = string.Empty;
        private bool _isCancelEnabled = true;

        public GameRepairProgressWindowViewModel()
            : this(null, AppServices.IsInitialized ? AppServices.Dispatcher : null)
        {
        }

        public GameRepairProgressWindowViewModel(PatchVerifier verify, IUiDispatcher dispatcher = null)
        {
            _verify = verify;
            _dispatcher = dispatcher ?? (AppServices.IsInitialized ? AppServices.Dispatcher : null);

            SetupLoc();

            CancelCommand = new RelayCommand(TryCancel, () => IsCancelEnabled);

            _timer = new Timer
            {
                AutoReset = true,
                Interval = DefaultPollIntervalMs,
            };
            _timer.Elapsed += ViewUpdateTimerOnElapsed;
        }

        private void SetupLoc()
        {
            DownloadingMetaLoc = Loc.Localize("NowDownloadingMeta", "Downloading meta files...");
            VerifyingLoc = Loc.Localize("NowVerifying", "Verifying game files...");
            RepairingLoc = Loc.Localize("NowRepairing", "Repairing game files...");
            ConnectingLoc = Loc.Localize("NowRepairingConnecting", "Connecting...");
            ReattemptWaitingLoc = Loc.Localize("NowRepairingReattemptWaiting", "Waiting before trying again...");
            FinishingLoc = Loc.Localize("NowRepairingFinishing", "Finishing...");
            CancelWithShortcutLoc = Loc.Localize("Cancel", "_Cancel");
            SpeedUnitPerSecLoc = Loc.Localize("SpeedUnitPerSecLoc", "{0}/s");
            EstimatedRemainingDurationLoc = Loc.Localize("EstimatedRemainingDuration", "{0:00}:{1:00} remaining");
            EstimatedRemainingDurationWithHoursLoc = Loc.Localize("EstimatedRemainingDurationWithHours", "{0:00}:{1:00}:{2:00} remaining");
        }

        public string DownloadingMetaLoc { get; private set; }
        public string VerifyingLoc { get; private set; }
        public string RepairingLoc { get; private set; }
        public string ConnectingLoc { get; private set; }
        public string ReattemptWaitingLoc { get; private set; }
        public string FinishingLoc { get; private set; }
        public string CancelWithShortcutLoc { get; private set; }
        public string SpeedUnitPerSecLoc { get; private set; }
        public string EstimatedRemainingDurationLoc { get; private set; }
        public string EstimatedRemainingDurationWithHoursLoc { get; private set; }

        public ObservableCollection<RepairProgressSlotViewModel> ProgressSlots { get; } = new();

        public string CurrentStepText
        {
            get => _currentStepText;
            private set => SetProperty(ref _currentStepText, value);
        }

        public string StatusText
        {
            get => _statusText;
            private set => SetProperty(ref _statusText, value);
        }

        public string SpeedText
        {
            get => _speedText;
            private set => SetProperty(ref _speedText, value);
        }

        public string EstimatedTimeText
        {
            get => _estimatedTimeText;
            private set => SetProperty(ref _estimatedTimeText, value);
        }

        public bool IsCancelEnabled
        {
            get => _isCancelEnabled;
            private set
            {
                if (SetProperty(ref _isCancelEnabled, value))
                    CancelCommand.NotifyCanExecuteChanged();
            }
        }

        public bool CanClose =>
            _verify == null ||
            (_verify.State != PatchVerifier.VerifyState.DownloadMeta &&
             _verify.State != PatchVerifier.VerifyState.VerifyAndRepair);

        public IRelayCommand CancelCommand { get; }

        public void StartMonitoring()
        {
            if (_disposed || _verify == null)
                return;

            IsCancelEnabled = true;
            _timer.Enabled = true;
            QueueStatusUpdate();
        }

        public void StartMonitoring(PatchVerifier verify)
        {
            _verify = verify ?? throw new ArgumentNullException(nameof(verify));
            StartMonitoring();
        }

        public void StopMonitoring()
        {
            if (_disposed)
                return;

            _timer.Enabled = false;
        }

        public void TryCancel()
        {
            if (!IsCancelEnabled || _verify == null)
                return;

            IsCancelEnabled = false;
            _ = _verify.Cancel();
        }

        public string FormatEstimatedTime(long remaining, long speed)
        {
            if (speed == 0)
                return string.Format(EstimatedRemainingDurationWithHoursLoc, 99, 59, 59);
            var remainingSecs = (int)Math.Ceiling(1.0 * remaining / speed);
            remainingSecs = Math.Min(remainingSecs, 60 * 60 * 100 - 1);
            if (remainingSecs < 60 * 60)
                return string.Format(EstimatedRemainingDurationLoc, remainingSecs / 60, remainingSecs % 60);
            else
                return string.Format(EstimatedRemainingDurationWithHoursLoc, remainingSecs / 60 / 60, remainingSecs / 60 % 60, remainingSecs % 60);
        }

        private void ViewUpdateTimerOnElapsed(object sender, ElapsedEventArgs e)
        {
            QueueStatusUpdate();
        }

        private void QueueStatusUpdate()
        {
            if (_disposed || _verify == null)
                return;

            if (Interlocked.CompareExchange(ref _updateQueued, 1, 0) != 0)
                return;

            void ExecuteUpdate()
            {
                try
                {
                    if (!_disposed && _verify != null)
                        UpdateStatusDisplay();
                }
                finally
                {
                    Volatile.Write(ref _updateQueued, 0);
                }
            }

            if (_dispatcher == null || _dispatcher.CheckAccess())
            {
                ExecuteUpdate();
                return;
            }

            try
            {
                _dispatcher.Post(ExecuteUpdate);
            }
            catch
            {
                Volatile.Write(ref _updateQueued, 0);
            }
        }

        private void UpdateStatusDisplay()
        {
            var requestedIntervalMs = _verify.ProgressUpdateInterval == TimeSpan.Zero
                ? DefaultPollIntervalMs
                : _verify.ProgressUpdateInterval.TotalMilliseconds;
            var clampedIntervalMs = Math.Max(MinPollIntervalMs, requestedIntervalMs);
            if (Math.Abs(_timer.Interval - clampedIntervalMs) > 0.5)
                _timer.Interval = clampedIntervalMs;

            switch (_verify.State)
            {
                case PatchVerifier.VerifyState.DownloadMeta:
                    CurrentStepText = DownloadingMetaLoc;
                    StatusText = $"{Math.Min(_verify.PatchSetIndex + 1, _verify.PatchSetCount)}/{_verify.PatchSetCount} - {ApiHelpers.BytesToString(_verify.Progress)}/{ApiHelpers.BytesToString(_verify.Total)}";
                    SpeedText = string.Format(SpeedUnitPerSecLoc, ApiHelpers.BytesToString(_verify.Speed));
                    EstimatedTimeText = FormatEstimatedTime(_verify.Total - _verify.Progress, _verify.Speed);
                    SetSingleSlot($"{_verify.CurrentFile}", _verify.Total != 0 ? 100.0 * _verify.Progress / _verify.Total : 0);
                    break;

                case PatchVerifier.VerifyState.VerifyAndRepair:
                    CurrentStepText = _verify.CurrentMetaInstallState switch
                    {
                        IndexedZiPatchInstaller.InstallTaskState.NotStarted => VerifyingLoc,
                        _ => RepairingLoc,
                    };

                    StatusText = $"{Math.Min(_verify.PatchSetIndex + 1, _verify.PatchSetCount)}/{_verify.PatchSetCount} - {Math.Min(_verify.TaskIndex + 1, _verify.TaskCount)}/{_verify.TaskCount} - {ApiHelpers.BytesToString(_verify.Progress)}/{ApiHelpers.BytesToString(_verify.Total)}";

                    SpeedText = _verify.CurrentMetaInstallState switch
                    {
                        IndexedZiPatchInstaller.InstallTaskState.WaitingForReattempt => ReattemptWaitingLoc,
                        IndexedZiPatchInstaller.InstallTaskState.Connecting => ConnectingLoc,
                        IndexedZiPatchInstaller.InstallTaskState.Finishing => FinishingLoc,
                        _ => string.Format(SpeedUnitPerSecLoc, ApiHelpers.BytesToString(_verify.Speed)),
                    };

                    EstimatedTimeText = _verify.CurrentMetaInstallState switch
                    {
                        IndexedZiPatchInstaller.InstallTaskState.WaitingForReattempt => string.Empty,
                        IndexedZiPatchInstaller.InstallTaskState.Connecting => string.Empty,
                        IndexedZiPatchInstaller.InstallTaskState.Finishing => string.Empty,
                        _ => FormatEstimatedTime(_verify.Total - _verify.Progress, _verify.Speed),
                    };

                    if (!_verify.IsDownloading)
                    {
                        SetSingleSlot($"{_verify.CurrentFile}", _verify.Total != 0 ? 100.0 * _verify.Progress / _verify.Total : 0);
                    }
                    else
                    {
                        UpdateInstallProgressDisplay();
                    }

                    break;

                default:
                    CurrentStepText = string.Empty;
                    StatusText = $"{Math.Min(_verify.TaskIndex + 1, _verify.TaskCount)}/{_verify.TaskCount}";
                    SpeedText = string.Empty;
                    EstimatedTimeText = string.Empty;
                    SetSingleSlot(string.Empty, _verify.State == PatchVerifier.VerifyState.Done ? 100.0 : 0.0);
                    break;
            }
        }

        private void SetSingleSlot(string infoText, double progressValue)
        {
            _installSlotBySourceIndex.Clear();
            _installSourceIndicesInOrder.Clear();
            EnsureSlotCount(1);
            var slot = ProgressSlots[0];
            slot.InfoText = infoText;
            slot.ProgressValue = progressValue;
            slot.IsIndeterminate = false;
        }

        private void UpdateInstallProgressDisplay()
        {
            var entries = _verify.GetCurrentInstallProgressEntries();
            var desiredVisibleCount = Math.Min(_verify.CurrentInstallBrokenFileCount, MaxInstallProgressSlots);
            if (entries.Count == 0 || desiredVisibleCount <= 0)
            {
                _installSlotBySourceIndex.Clear();
                _installSourceIndicesInOrder.Clear();
                EnsureSlotCount(0);
                return;
            }

            foreach (var sourceIndex in _installSourceIndicesInOrder.Where(x => !entries.ContainsKey(x)).ToList())
            {
                _installSlotBySourceIndex.Remove(sourceIndex);
                _installSourceIndicesInOrder.Remove(sourceIndex);
            }

            foreach (var sourceIndex in entries.Keys.OrderBy(x => x))
            {
                if (_installSlotBySourceIndex.ContainsKey(sourceIndex))
                    continue;

                if (_installSourceIndicesInOrder.Count >= MaxInstallProgressSlots)
                    break;

                _installSourceIndicesInOrder.Add(sourceIndex);
                _installSlotBySourceIndex[sourceIndex] = _installSourceIndicesInOrder.Count - 1;
            }

            var visibleCount = Math.Min(desiredVisibleCount, _installSourceIndicesInOrder.Count);
            EnsureSlotCount(visibleCount);

            foreach (var pair in _installSlotBySourceIndex)
            {
                if (!entries.TryGetValue(pair.Key, out var entry))
                    continue;

                if (pair.Value >= visibleCount)
                    continue;

                var slot = ProgressSlots[pair.Value];
                slot.InfoText = entry.FilePath;
                slot.ProgressValue = entry.Total > 0 ? 100.0 * entry.Progress / entry.Total : 0;
                slot.IsIndeterminate = false;
            }
        }

        private void EnsureSlotCount(int count)
        {
            while (ProgressSlots.Count < count)
                ProgressSlots.Add(new RepairProgressSlotViewModel());

            while (ProgressSlots.Count > count)
                ProgressSlots.RemoveAt(ProgressSlots.Count - 1);
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _timer.Enabled = false;
            _timer.Elapsed -= ViewUpdateTimerOnElapsed;
            _timer.Dispose();
        }
    }
}
