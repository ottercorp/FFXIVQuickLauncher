#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;

namespace XIVLauncher.Common.Patching.Rpc
{
    public readonly struct PipeRpcResponse
    {
        public bool Success { get; }
        public byte[] Data { get; }

        public PipeRpcResponse(bool success, byte[] data)
        {
            Success = success;
            Data = data;
        }
    }

    /// <summary>
    /// Cross-platform, NativeAOT-compatible bidirectional binary RPC channel over <see cref="NamedPipeServerStream"/>
    /// / <see cref="NamedPipeClientStream"/>, replacing <c>SharedMemory.RpcBuffer</c> without <c>Reflection.Emit</c>.
    /// </summary>
    public sealed class PipeRpcBuffer : IDisposable
    {
        private const byte FrameKindRequest = 1;
        private const byte FrameKindResponse = 2;
        private const int HeaderSize = 13; // 1 byte kind + 8 bytes msgId + 4 bytes length

        private readonly Stream _pipe;
        private readonly bool _isServer;
        private readonly Action<ulong, byte[]>? _syncHandler;
        private readonly Func<ulong, byte[], Task<byte[]>>? _asyncHandler;
        private readonly SemaphoreSlim _writeLock = new(1, 1);
        private readonly ConcurrentDictionary<ulong, TaskCompletionSource<PipeRpcResponse>> _pending = new();
        private readonly TaskCompletionSource<bool> _connectedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly CancellationTokenSource _cts = new();

        private long _nextMsgId;
        private int _disposed;

        public PipeRpcBuffer(string channelName, bool isServer, Action<ulong, byte[]> handler)
            : this(channelName, isServer, handler ?? throw new ArgumentNullException(nameof(handler)), null)
        {
        }

        public PipeRpcBuffer(string channelName, bool isServer, Func<ulong, byte[], Task<byte[]>> asyncHandler)
            : this(channelName, isServer, null, asyncHandler ?? throw new ArgumentNullException(nameof(asyncHandler)))
        {
        }

        private PipeRpcBuffer(
            string channelName,
            bool isServer,
            Action<ulong, byte[]>? syncHandler,
            Func<ulong, byte[], Task<byte[]>>? asyncHandler)
        {
            if (string.IsNullOrWhiteSpace(channelName))
                throw new ArgumentException("Channel name cannot be empty.", nameof(channelName));

            _isServer = isServer;
            _syncHandler = syncHandler;
            _asyncHandler = asyncHandler;

            _pipe = isServer
                ? new NamedPipeServerStream(channelName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous)
                : new NamedPipeClientStream(".", channelName, PipeDirection.InOut, PipeOptions.Asynchronous);

            _ = Task.Run(RunLoopAsync);
        }

        public PipeRpcResponse RemoteRequest(byte[] data, int timeoutMs = 30000)
        {
            return RemoteRequestAsync(data, timeoutMs, CancellationToken.None).GetAwaiter().GetResult();
        }

        public async Task<PipeRpcResponse> RemoteRequestAsync(
            byte[] data,
            int timeoutMs = 30000,
            CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token, cancellationToken);
            var timeout = timeoutMs > 0 ? TimeSpan.FromMilliseconds(timeoutMs) : Timeout.InfiniteTimeSpan;

            await _connectedTcs.Task.WaitAsync(timeout, linkedCts.Token).ConfigureAwait(false);

            var msgId = (ulong)Interlocked.Increment(ref _nextMsgId);
            var tcs = new TaskCompletionSource<PipeRpcResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[msgId] = tcs;

            try
            {
                await WriteFrameAsync(FrameKindRequest, msgId, data ?? Array.Empty<byte>(), linkedCts.Token).ConfigureAwait(false);
                return await tcs.Task.WaitAsync(timeout, linkedCts.Token).ConfigureAwait(false);
            }
            finally
            {
                _pending.TryRemove(msgId, out _);
            }
        }

        private async Task RunLoopAsync()
        {
            try
            {
                if (_isServer)
                {
                    await ((NamedPipeServerStream)_pipe).WaitForConnectionAsync(_cts.Token).ConfigureAwait(false);
                }
                else
                {
                    await ((NamedPipeClientStream)_pipe).ConnectAsync(30000, _cts.Token).ConfigureAwait(false);
                }

                _connectedTcs.TrySetResult(true);

                var header = new byte[HeaderSize];
                while (!_cts.IsCancellationRequested)
                {
                    await _pipe.ReadExactlyAsync(header, _cts.Token).ConfigureAwait(false);

                    var kind = header[0];
                    var msgId = BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(1, 8));
                    var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(9, 4));
                    if (length < 0)
                        throw new InvalidDataException($"Negative RPC payload length: {length}");

                    var payload = length == 0 ? Array.Empty<byte>() : new byte[length];
                    if (length > 0)
                    {
                        await _pipe.ReadExactlyAsync(payload, _cts.Token).ConfigureAwait(false);
                    }

                    if (kind == FrameKindResponse)
                    {
                        if (_pending.TryRemove(msgId, out var tcs))
                            tcs.TrySetResult(new PipeRpcResponse(true, payload));
                    }
                    else if (kind == FrameKindRequest)
                    {
                        _ = Task.Run(() => HandleIncomingRequestAsync(msgId, payload));
                    }
                }
            }
            catch (EndOfStreamException)
            {
                // Peer disconnected cleanly
            }
            catch (OperationCanceledException)
            {
                // Disposed / cancelled
            }
            catch (IOException)
            {
                // Pipe broken
            }
            catch (ObjectDisposedException)
            {
                // Disposed
            }
            catch (Exception ex)
            {
                _connectedTcs.TrySetException(ex);
            }
            finally
            {
                _connectedTcs.TrySetCanceled();
                FailPendingRequests();
            }
        }

        private async Task HandleIncomingRequestAsync(ulong msgId, byte[] payload)
        {
            byte[] responseBytes = Array.Empty<byte>();
            try
            {
                if (_asyncHandler != null)
                {
                    responseBytes = await _asyncHandler(msgId, payload).ConfigureAwait(false) ?? Array.Empty<byte>();
                }
                else
                {
                    _syncHandler?.Invoke(msgId, payload);
                }
            }
            catch
            {
                // Keep RPC pipe alive and send empty response so caller doesn't hang forever
            }

            try
            {
                if (Volatile.Read(ref _disposed) == 0 && !_cts.IsCancellationRequested)
                {
                    await WriteFrameAsync(FrameKindResponse, msgId, responseBytes, _cts.Token).ConfigureAwait(false);
                }
            }
            catch
            {
                // Pipe already closed
            }
        }

        private async Task WriteFrameAsync(byte kind, ulong msgId, byte[] payload, CancellationToken ct)
        {
            await _writeLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var header = new byte[HeaderSize];
                header[0] = kind;
                BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(1, 8), msgId);
                BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(9, 4), payload.Length);

                await _pipe.WriteAsync(header, ct).ConfigureAwait(false);
                if (payload.Length > 0)
                {
                    await _pipe.WriteAsync(payload, ct).ConfigureAwait(false);
                }
                await _pipe.FlushAsync(ct).ConfigureAwait(false);
            }
            finally
            {
                _writeLock.Release();
            }
        }

        private void FailPendingRequests()
        {
            foreach (var key in _pending.Keys)
            {
                if (_pending.TryRemove(key, out var tcs))
                    tcs.TrySetResult(new PipeRpcResponse(false, Array.Empty<byte>()));
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            _cts.Cancel();
            _connectedTcs.TrySetCanceled();
            FailPendingRequests();

            try { _pipe.Dispose(); } catch { /* ignore */ }
            _cts.Dispose();
            _writeLock.Dispose();
        }
    }
}
