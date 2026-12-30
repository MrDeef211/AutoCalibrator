using System.Net.Sockets;

namespace AutoCalibrator.ModbusMaster;

/// <summary>
/// TCP connection and request serialization shared by all master protocols.
/// </summary>
public abstract class TcpMasterBase : IMasterProtocol
{
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private TcpClient? _client;
    private NetworkStream? _stream;
    private TimeSpan _timeout;
    private bool _disposed;

    protected TcpMasterBase(string host, int port, byte address, TimeSpan? timeout)
    {
        if (string.IsNullOrWhiteSpace(host))
            throw new ArgumentException("Host cannot be empty.", nameof(host));
        if (port is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port));

        Host = host;
        Port = port;
        Address = address;
        _timeout = timeout ?? TimeSpan.FromSeconds(3);
        if (_timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout));
    }

    public string Host { get; }

    public int Port { get; }

    public byte Address { get; }

    public TimeSpan Timeout
    {
        get => _timeout;
        set
        {
            if (value <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(value));
            _timeout = value;
        }
    }

    public bool IsConnected => _client is { Connected: true } && _stream is not null;

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsConnected)
                return;

            CloseConnection();
            var client = new TcpClient { NoDelay = true };
            try
            {
                using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutSource.CancelAfter(Timeout);
                await client.ConnectAsync(Host, Port, timeoutSource.Token).ConfigureAwait(false);
                _client = client;
                _stream = client.GetStream();
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                client.Dispose();
                throw new TimeoutException($"Connection to {Host}:{Port} timed out.");
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            CloseConnection();
        }
        finally
        {
            _ioLock.Release();
        }
    }

    /// <summary>
    /// Executes one complete request/response exchange while holding the connection lock.
    /// </summary>
    protected async Task<T> ExchangeAsync<T>(
        Func<NetworkStream, CancellationToken, Task<T>> exchange,
        CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsConnected || _stream is null)
                throw new InvalidOperationException("The master is not connected. Call ConnectAsync first.");

            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(Timeout);
            try
            {
                return await exchange(_stream, timeoutSource.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                CloseConnection();
                throw new TimeoutException($"Request to {Host}:{Port} timed out.");
            }
            catch
            {
                // A failed exchange may leave a partial frame in the TCP stream.
                CloseConnection();
                throw;
            }
        }
        finally
        {
            _ioLock.Release();
        }
    }

    protected static async Task WriteFrameAsync(
        NetworkStream stream,
        ReadOnlyMemory<byte> frame,
        CancellationToken cancellationToken)
    {
        await stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
    }

    protected static async Task<byte[]> ReadFrameAsync(
        NetworkStream stream,
        int length,
        CancellationToken cancellationToken)
    {
        var frame = new byte[length];
        var offset = 0;
        while (offset < length)
        {
            var read = await stream.ReadAsync(frame.AsMemory(offset), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                throw new EndOfStreamException("The remote device closed the TCP connection.");
            offset += read;
        }
        return frame;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;

        await _ioLock.WaitAsync().ConfigureAwait(false);
        try
        {
            CloseConnection();
        }
        finally
        {
            _ioLock.Release();
            _ioLock.Dispose();
        }
        GC.SuppressFinalize(this);
    }

    private void CloseConnection()
    {
        _stream?.Dispose();
        _client?.Dispose();
        _stream = null;
        _client = null;
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
