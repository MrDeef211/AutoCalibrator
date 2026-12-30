using System.Buffers.Binary;

namespace AutoCalibrator.ModbusMaster;

/// <summary>
/// CRC-16/Modbus (poly 0xA001, initial value 0xFFFF), stored little-endian in frames.
/// </summary>
internal static class ModbusCrc
{
    public static ushort Compute(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (byte value in data)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 1) != 0 ? (ushort)((crc >> 1) ^ 0xA001) : (ushort)(crc >> 1);
        }
        return crc;
    }

    public static void Append(Span<byte> frame)
    {
        ushort crc = Compute(frame[..^2]);
        BinaryPrimitives.WriteUInt16LittleEndian(frame[^2..], crc);
    }

    public static bool IsValid(ReadOnlySpan<byte> frame) =>
        frame.Length >= 2 && Compute(frame) == 0;
}
