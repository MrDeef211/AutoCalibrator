namespace AutoCalibrator.ModbusMaster.Connection;

/// <summary>
/// Adapts a <see cref="Stream"/> (SerialPort.BaseStream, NetworkStream, etc.) to <see cref="ICommunicationBus"/>.
/// </summary>
public sealed class StreamCommunicationBus(Stream stream, bool leaveOpen = true) : ICommunicationBus, IDisposable
{
    private readonly Stream _stream = stream ?? throw new ArgumentNullException(nameof(stream));

    public async Task WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        await _stream.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
        await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        _stream.ReadAsync(buffer, cancellationToken).AsTask();

    public void Dispose()
    {
        if (!leaveOpen)
            _stream.Dispose();
    }
}
