using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Serilog;

namespace XIVLauncher.Common.Game.Patch.Acquisition
{
    internal class NetDownloaderPatchAcquisition : PatchAcquisition
    {
        private static readonly HttpClient Client = CreateHttpClient();

        private readonly DirectoryInfo _patchStore;
        private readonly long _maxBytesPerSecond;
        private CancellationTokenSource? _cts;

        private string DownloadTempPath => Path.Combine(_patchStore.FullName, "temp");

        public NetDownloaderPatchAcquisition(DirectoryInfo patchStore, long maxBytesPerSecond)
        {
            this._patchStore = patchStore;
            this._maxBytesPerSecond = maxBytesPerSecond;
        }

        private static HttpClient CreateHttpClient()
        {
            var handler = new SocketsHttpHandler
            {
                ConnectTimeout = TimeSpan.FromSeconds(15),
                PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            };

            var client = new HttpClient(handler)
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(Constants.PatcherUserAgent);
            client.DefaultRequestHeaders.Accept.ParseAdd("*/*");
            return client;
        }

        public override async Task StartDownloadAsync(string url, FileInfo outFile)
        {
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;

            Directory.CreateDirectory(DownloadTempPath);
            if (outFile.Directory != null)
                Directory.CreateDirectory(outFile.Directory.FullName);

            var tempFile = Path.Combine(DownloadTempPath, $"{Guid.NewGuid():N}.part");
            const int maxAttempts = 5;

            try
            {
                for (var attempt = 1; ; attempt++)
                {
                    ct.ThrowIfCancellationRequested();

                    try
                    {
                        using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                        response.EnsureSuccessStatusCode();

                        await using var remoteStream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                        await using (var localStream = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                        {
                            var buffer = new byte[65536];
                            long totalReceived = 0;
                            var speedWindowBytes = 0L;
                            var stopwatch = Stopwatch.StartNew();
                            var lastReportTicks = stopwatch.ElapsedMilliseconds;
                            long lastSpeed = 0;

                            while (true)
                            {
                                using var readTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                                readTimeoutCts.CancelAfter(TimeSpan.FromSeconds(15));

                                int read;
                                try
                                {
                                    read = await remoteStream.ReadAsync(buffer.AsMemory(0, buffer.Length), readTimeoutCts.Token).ConfigureAwait(false);
                                }
                                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                                {
                                    throw new TimeoutException($"Timed out while reading patch stream from {url}");
                                }

                                if (read == 0)
                                    break;

                                await localStream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                                totalReceived += read;
                                speedWindowBytes += read;

                                if (_maxBytesPerSecond > 0)
                                {
                                    var expectedMs = (double)totalReceived / _maxBytesPerSecond * 1000.0;
                                    var delayMs = expectedMs - stopwatch.Elapsed.TotalMilliseconds;
                                    if (delayMs > 5)
                                        await Task.Delay((int)Math.Min(delayMs, 1000), ct).ConfigureAwait(false);
                                }

                                var elapsedMs = stopwatch.ElapsedMilliseconds;
                                if (elapsedMs - lastReportTicks >= 200)
                                {
                                    var deltaMs = Math.Max(1, elapsedMs - lastReportTicks);
                                    lastSpeed = speedWindowBytes * 1000 / deltaMs;
                                    speedWindowBytes = 0;
                                    lastReportTicks = elapsedMs;

                                    OnProgressChanged(new AcquisitionProgress
                                    {
                                        BytesPerSecondSpeed = lastSpeed,
                                        Progress = totalReceived,
                                    });
                                }
                            }

                            OnProgressChanged(new AcquisitionProgress
                            {
                                BytesPerSecondSpeed = lastSpeed,
                                Progress = totalReceived,
                            });
                        }

                        File.Move(tempFile, outFile.FullName, overwrite: true);
                        OnComplete(AcquisitionResult.Success);
                        return;
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex) when (attempt < maxAttempts)
                    {
                        Log.Warning(ex, "[WEB] Attempt {Attempt}/{MaxAttempts} failed for {Url}, retrying...", attempt, maxAttempts, url);
                        await Task.Delay(TimeSpan.FromSeconds(Math.Min(5, attempt)), ct).ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                Log.Information("[WEB] Download cancelled for {0}", url);
                TryDeleteTemp(tempFile);
                OnComplete(AcquisitionResult.Cancelled);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "[WEB] Download failed for {0} with reason {1}", url, ex);
                TryDeleteTemp(tempFile);
                OnComplete(AcquisitionResult.Error);
            }
        }

        public override Task CancelAsync()
        {
            _cts?.Cancel();
            return Task.CompletedTask;
        }

        private static void TryDeleteTemp(string tempFile)
        {
            try
            {
                if (File.Exists(tempFile))
                    File.Delete(tempFile);
            }
            catch
            {
                // Ignore temp cleanup failure.
            }
        }
    }
}
