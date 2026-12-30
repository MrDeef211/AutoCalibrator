namespace AutoCalibrator.ModbusMaster;

/// <summary>
/// Memory operations provided by the native Siam protocol.
/// </summary>
public interface ISiamMaster : IMasterProtocol
{
    /// <summary>
    /// Gets or sets the maximum payload size of one Siam request.
    /// Larger operations are split into consecutive requests.
    /// </summary>
    int MaxBlockSize { get; set; }

    Task<byte[]> ReadMemoryAsync(
        uint address,
        int length,
        CancellationToken cancellationToken = default);

    Task WriteMemoryAsync(
        uint address,
        ReadOnlyMemory<byte> data,
        CancellationToken cancellationToken = default);
}
