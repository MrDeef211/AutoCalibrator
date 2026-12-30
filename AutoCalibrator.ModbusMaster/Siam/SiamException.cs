namespace AutoCalibrator.ModbusMaster;

/// <summary>
/// Represents an error response returned by a Siam device.
/// </summary>
public sealed class SiamException : Exception
{
    public SiamException(byte command)
        : base($"Siam command 0x{command:X2} returned an error response.")
    {
        Command = command;
    }

    public byte Command { get; }
}
