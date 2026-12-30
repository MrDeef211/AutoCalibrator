namespace AutoCalibrator.ModbusMaster;

/// <summary>
/// Represents an exception response returned by a Modbus server.
/// </summary>
public sealed class ModbusException : Exception
{
    public ModbusException(byte functionCode, byte exceptionCode)
        : base($"Modbus function 0x{functionCode:X2} returned exception code 0x{exceptionCode:X2}.")
    {
        FunctionCode = functionCode;
        ExceptionCode = exceptionCode;
    }

    public byte FunctionCode { get; }

    public byte ExceptionCode { get; }
}
