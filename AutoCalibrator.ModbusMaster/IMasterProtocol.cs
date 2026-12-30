namespace AutoCalibrator.ModbusMaster;

/// <summary>
/// Common connection contract for TCP-based master protocols.
/// </summary>
public interface IMasterProtocol : IAsyncDisposable
{
    string Host { get; }

    int Port { get; }

    /// <summary>
    /// Gets the Modbus unit identifier, RTU slave address, or Siam device address.
    /// </summary>
    byte Address { get; }

    TimeSpan Timeout { get; set; }

    bool IsConnected { get; }

    Task ConnectAsync(CancellationToken cancellationToken = default);

    Task DisconnectAsync(CancellationToken cancellationToken = default);
}
