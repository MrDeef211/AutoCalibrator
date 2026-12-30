using System.Buffers.Binary;

namespace AutoCalibrator.ModbusMaster;

internal static class Crc16Modbus
{
    public static ushort Compute(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
                crc = (crc & 1) != 0
                    ? (ushort)((crc >> 1) ^ 0xA001)
                    : (ushort)(crc >> 1);
        }
        return crc;
    }

    public static bool IsValid(ReadOnlySpan<byte> frameWithCrc) => Compute(frameWithCrc) == 0;

    public static void Append(Span<byte> destination, ReadOnlySpan<byte> data)
        => BinaryPrimitives.WriteUInt16LittleEndian(destination, Compute(data));
}
