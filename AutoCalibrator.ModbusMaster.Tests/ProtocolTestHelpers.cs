using System.Buffers.Binary;
using System.Net.Sockets;

namespace AutoCalibrator.ModbusMaster.Tests;

internal static class ProtocolTestHelpers
{
    public static async Task<byte[]> ReadExactlyAsync(NetworkStream stream, int length)
    {
        var result = new byte[length];
        var offset = 0;
        while (offset < length)
        {
            var read = await stream.ReadAsync(result.AsMemory(offset));
            Assert.True(read > 0, "The master closed the connection before sending a complete request.");
            offset += read;
        }
        return result;
    }

    public static async Task WriteFragmentedAsync(NetworkStream stream, byte[] frame)
    {
        for (var offset = 0; offset < frame.Length;)
        {
            var count = Math.Min(offset % 3 + 1, frame.Length - offset);
            await stream.WriteAsync(frame.AsMemory(offset, count));
            offset += count;
            await Task.Yield();
        }
    }

    public static byte[] AddCrc(ReadOnlySpan<byte> frame)
    {
        var result = new byte[frame.Length + 2];
        frame.CopyTo(result);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(frame.Length), Crc(frame));
        return result;
    }

    public static void AssertValidCrc(ReadOnlySpan<byte> frame)
        => Assert.Equal(0, Crc(frame));

    public static byte[] SiamReadResponse(byte[] request, byte[] data)
    {
        var header = SiamHeader(request);
        var dataAndCrc = AddCrc(data);
        return Combine(header, dataAndCrc);
    }

    public static byte[] SiamWriteResponse(byte[] request) => SiamHeader(request);

    private static byte[] SiamHeader(byte[] request)
    {
        var header = request.AsSpan(0, 12).ToArray();
        return header;
    }

    private static ushort Crc(ReadOnlySpan<byte> data)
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

    private static byte[] Combine(params byte[][] parts)
    {
        var result = new byte[parts.Sum(part => part.Length)];
        var offset = 0;
        foreach (var part in parts)
        {
            part.CopyTo(result, offset);
            offset += part.Length;
        }
        return result;
    }
}
