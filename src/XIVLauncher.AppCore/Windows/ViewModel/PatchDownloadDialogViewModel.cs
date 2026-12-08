using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Timers;
using CheapLoc;
using XIVLauncher.Common.Game.Patch;
using XIVLauncher.Common.Util;
using XIVLauncher.Services;
using Timer = System.Timers.Timer;

namespace XIVLauncher.Windows.ViewModel
{
    public class PatchDownloadDialogViewModel : ViewModelBase, IDisposable
    {
        private const double PollIntervalMs = 200;

        private readonly IUiDispatcher _dispatcher;
        private readonly Timer _timer;

        private PatchManager _manager;
        private int _updateQueued;
        private bool _disposed;

        private string _patchProgressText;
        private string _installingText;
        private string _bytesLeftText;
        private string _timeLeftText;

        public PatchDownloadDialogViewModel()
            : this(null, AppServices.IsInitialized ? AppServices.Dispatcher : null)
        {
        }

        public PatchDownloadDialogViewModel(PatchManager manager, IUiDispatcher dispatcher = null)
        {
            _manager = manager;
            _dispatcher = dispatcher ?? (AppServices.IsInitialized ? AppServices.Dispatcher : null);

            SetupLoc();

            _patchProgressText = PatchPreparingLoc;
            _installingText = PatchInstallingLoc;
            _bytesLeftText = PatchPreparingLoc;
            _timeLeftText = PatchPreparingLoc;

            for (var i = 0; i < PatchManager.MAX_DOWNLOADS_AT_ONCE; i++)
            {
                ProgressSlots.Add(new PatchProgressSlotViewModel
                {
                    InfoText = PatchDoneLoc,
                    ProgressValue = 0,
                    IsIndeterminate = false,
                    State = PatchSlotState.Idle,
                });
            }

            _timer = new Timer
            {
                AutoReset = true,
                Interval = PollIntervalMs,
            };
            _timer.Elapsed += ViewUpdateTimerOnElapsed;
        }

        private void SetupLoc()
        {
            PatchPreparingLoc = Loc.Localize("PatchPreparing", "Preparing...");
            PatchGeneralStatusLoc = Loc.Localize("PatchGeneralStatus", "Patching through {0} updates...");
            PatchCheckingLoc = Loc.Localize("PatchChecking", "Checking...");
            PatchDoneLoc = Loc.Localize("PatchDone", "Download done!");
            PatchInstallingLoc = Loc.Localize("PatchInstalling", "Installing...");
            PatchInstallingFormattedLoc = Loc.Localize("PatchInstallingFormatted", "Installing #{0}...");
            PatchInstallingIdleLoc = Loc.Localize("PatchInstallingIdle", "Waiting for download...");
            PatchEtaLoc = Loc.Localize("PatchEta", "{0} left to download at {1}/s.");
            PatchEtaTimeLoc = new[]
            {
                Loc.Localize("PatchEtaTimeDays", "Download ETA: {0}d {1}h {2}m {3}s"),
                Loc.Localize("PatchEtaTimeHours", "Download ETA: {0}h {1}m {2}s"),
                Loc.Localize("PatchEtaTimeMinutes", "Download ETA: {0}m {1}s"),
                Loc.Localize("PatchEtaTimeSeconds", "Download ETA: {0}s"),
            };
        }

        public string PatchPreparingLoc { get; private set; }
        public string PatchGeneralStatusLoc { get; private set; }
        public string PatchCheckingLoc { get; private set; }
        public string PatchDoneLoc { get; private set; }
        public string PatchInstallingLoc { get; private set; }
        public string PatchInstallingFormattedLoc { get; private set; }
        public string PatchInstallingIdleLoc { get; private set; }
        public string PatchEtaLoc { get; private set; }
        public string[] PatchEtaTimeLoc { get; private set; }

        public ObservableCollection<PatchProgressSlotViewModel> ProgressSlots { get; } = new();

        public string PatchProgressText
        {
            get => _patchProgressText;
            private set => SetProperty(ref _patchProgressText, value);
        }

        public string InstallingText
        {
            get => _installingText;
            private set => SetProperty(ref _installingText, value);
        }

        public string BytesLeftText
        {
            get => _bytesLeftText;
            private set => SetProperty(ref _bytesLeftText, value);
        }

        public string TimeLeftText
        {
            get => _timeLeftText;
            private set => SetProperty(ref _timeLeftText, value);
        }

        // We can't cancel active patching yet, so only allow closing when patching has completed or no manager is attached.
        public bool CanClose => _manager == null || (_manager.DownloadsDone && !_manager.IsInstallerBusy);

        public void StartMonitoring()
        {
            if (_disposed || _manager == null)
                return;

            _timer.Enabled = true;
            QueueStatusUpdate();
        }

        public void StartMonitoring(PatchManager manager)
        {
            _manager = manager ?? throw new ArgumentNullException(nameof(manager));
            StartMonitoring();
        }

        public void StopMonitoring()
        {
            if (_disposed)
                return;

            _timer.Enabled = false;
        }

        public void SetGeneralProgress(int curr, int final, bool busy)
        {
            PatchProgressText = string.Format(PatchGeneralStatusLoc, $"{curr}/{final}");
            InstallingText = busy ? string.Format(PatchInstallingFormattedLoc, curr) : PatchInstallingIdleLoc;
        }

        public void SetLeft(long left, double rate)
        {
            var eta = rate == 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(left / rate);
            BytesLeftText = string.Format(PatchEtaLoc, ApiHelpers.BytesToString(left), ApiHelpers.BytesToString(rate));
            TimeLeftText = ApiHelpers.GetTimeLeft(eta, PatchEtaTimeLoc);
        }

        public void SetPatchProgress(int index, string patchName, double pct, bool indeterminate, PatchSlotState state = PatchSlotState.Downloading)
        {
            if (index < 0 || index >= ProgressSlots.Count)
                return;

            var slot = ProgressSlots[index];
            slot.InfoText = patchName;
            slot.ProgressValue = pct;
            slot.IsIndeterminate = indeterminate;
            slot.State = state;
        }

        private void ViewUpdateTimerOnElapsed(object sender, ElapsedEventArgs e)
        {
            QueueStatusUpdate();
        }

        private void QueueStatusUpdate()
        {
            if (_disposed || _manager == null)
                return;

            if (Interlocked.CompareExchange(ref _updateQueued, 1, 0) != 0)
                return;

            void ExecuteUpdate()
            {
                try
                {
                    if (!_disposed && _manager != null)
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
            SetGeneralProgress(_manager.CurrentInstallIndex, _manager.Downloads.Count, _manager.IsInstallerBusy);

            for (var i = 0; i < PatchManager.MAX_DOWNLOADS_AT_ONCE; i++)
            {
                var activePatch = _manager.Actives[i];

                if (_manager.Slots[i] == PatchManager.SlotState.Done || activePatch == null)
                {
                    SetPatchProgress(i, PatchDoneLoc, 100d, false, PatchSlotState.Done);
                    continue;
                }

                if (_manager.Slots[i] == PatchManager.SlotState.Checking)
                {
                    SetPatchProgress(
                        i,
                        $"{activePatch.Patch} ({PatchCheckingLoc})",
                        100d,
                        true,
                        PatchSlotState.Checking);
                }
                else
                {
                    var pct = activePatch.Patch.Length > 0
                        ? Math.Round((double)(100 * _manager.Progresses[i]) / activePatch.Patch.Length, 2)
                        : 0;
                    SetPatchProgress(
                        i,
                        $"{activePatch.Patch} ({pct:#0.0}%, {ApiHelpers.BytesToString(_manager.Speeds[i])}/s)",
                        pct,
                        false,
                        PatchSlotState.Downloading);
                }
            }

            if (_manager.DownloadsDone)
            {
                SetLeft(0, 0);
            }
            else
            {
                SetLeft(_manager.AllDownloadsLength < 0 ? 0 : _manager.AllDownloadsLength, _manager.Speeds.Sum());
            }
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
