namespace AutoCalibrator.ModbusMaster.Connection;

/// <summary>
/// Duplex byte transport (serial port, TCP socket, virtual port, etc.).
/// </summary>
public interface ICommunicationBus
{
    Task WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default);

    Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default);
}
