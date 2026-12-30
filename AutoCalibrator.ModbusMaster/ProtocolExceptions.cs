namespace AutoCalibrator.ModbusMaster;

public class ProtocolException : Exception
{
    public ProtocolException(string message) : base(message) { }

    public ProtocolException(string message, Exception? innerException) : base(message, innerException) { }
}

public sealed class ModbusProtocolException : ProtocolException
{
    public byte? SlaveId { get; }

    public byte? FunctionCode { get; }

    /// <summary>Modbus exception code when the device returned a 0x80|function response.</summary>
    public byte? ExceptionCode { get; }

    public ModbusProtocolException(
        string message,
        byte? slaveId = null,
        byte? functionCode = null,
        byte? exceptionCode = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        SlaveId = slaveId;
        FunctionCode = functionCode;
        ExceptionCode = exceptionCode;
    }
}

public sealed class SiamProtocolException : ProtocolException
{
    public byte? DeviceAddress { get; }

    public byte? Command { get; }

    public ReadOnlyMemory<byte> ResponseFrame { get; }

    public SiamProtocolException(
        string message,
        byte? deviceAddress = null,
        byte? command = null,
        ReadOnlyMemory<byte> responseFrame = default)
        : base(message)
    {
        DeviceAddress = deviceAddress;
        Command = command;
        ResponseFrame = responseFrame;
    }
}
