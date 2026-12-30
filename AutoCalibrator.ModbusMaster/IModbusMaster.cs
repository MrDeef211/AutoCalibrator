namespace AutoCalibrator.ModbusMaster;

/// <summary>
/// Register operations shared by Modbus TCP and Modbus RTU over TCP.
/// </summary>
public interface IModbusMaster : IMasterProtocol
{
    /// <summary>Reads holding registers using function 0x03.</summary>
    Task<ushort[]> ReadHoldingRegistersAsync(
        ushort startAddress,
        ushort quantity,
        CancellationToken cancellationToken = default);

    /// <summary>Writes multiple holding registers using function 0x10.</summary>
    Task WriteMultipleRegistersAsync(
        ushort startAddress,
        ReadOnlyMemory<ushort> values,
        CancellationToken cancellationToken = default);

    /// <summary>Writes and then reads holding registers using function 0x17.</summary>
    Task<ushort[]> ReadWriteMultipleRegistersAsync(
        ushort readAddress,
        ushort readQuantity,
        ushort writeAddress,
        ReadOnlyMemory<ushort> writeValues,
        CancellationToken cancellationToken = default);
}
