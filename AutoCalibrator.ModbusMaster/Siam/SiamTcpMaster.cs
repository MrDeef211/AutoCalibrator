using System.Buffers.Binary;
using System.Net.Sockets;

namespace AutoCalibrator.ModbusMaster;

/// <summary>
/// Native Siam master carried over a raw TCP stream.
/// Frame format and CRC rules follow the SsCore Siam implementation.
/// </summary>
public sealed class SiamTcpMaster : TcpMasterBase, ISiamMaster
{
    private const byte ReadCommand = 0x01;
    private const byte WriteCommand = 0x02;
    private const int HeaderSize = 12;
    private const int CrcSize = 2;
    private const int MaximumPacketSize = 4096;

    private int _maxBlockSize = 26;

    public SiamTcpMaster(string host, int port, byte address = 1, TimeSpan? timeout = null)
        : base(host, port, address, timeout)
    {
    }

    public static int MaximumBlockSize => MaximumPacketSize - HeaderSize - CrcSize;

    public int MaxBlockSize
    {
        get => _maxBlockSize;
        set
        {
            if (value < 1 || value > MaximumBlockSize)
                throw new ArgumentOutOfRangeException(nameof(value), $"Block size must be between 1 and {MaximumBlockSize}.");
            _maxBlockSize = value;
        }
    }

    public async Task<byte[]> ReadMemoryAsync(
        uint address,
        int length,
        CancellationToken cancellationToken = default)
    {
        if (length < 0)
            throw new ArgumentOutOfRangeException(nameof(length));
        ValidateAddressRange(address, length);
        if (length == 0)
            return [];

        var result = new byte[length];
        var offset = 0;
        while (offset < length)
        {
            var blockLength = Math.Min(MaxBlockSize, length - offset);
            var block = await ExchangeMemoryAsync(
                    address + (uint)offset,
                    ReadCommand,
                    (ushort)blockLength,
                    ReadOnlyMemory<byte>.Empty,
                    cancellationToken)
                .ConfigureAwait(false);
            block.CopyTo(result.AsMemory(offset));
            offset += blockLength;
        }
        return result;
    }

    public async Task WriteMemoryAsync(
        uint address,
        ReadOnlyMemory<byte> data,
        CancellationToken cancellationToken = default)
    {
        ValidateAddressRange(address, data.Length);
        var offset = 0;
        while (offset < data.Length)
        {
            var blockLength = Math.Min(MaxBlockSize, data.Length - offset);
            await ExchangeMemoryAsync(
                    address + (uint)offset,
                    WriteCommand,
                    (ushort)blockLength,
                    data.Slice(offset, blockLength),
                    cancellationToken)
                .ConfigureAwait(false);
            offset += blockLength;
        }
    }

    private Task<byte[]> ExchangeMemoryAsync(
        uint address,
        byte command,
        ushort length,
        ReadOnlyMemory<byte> data,
        CancellationToken cancellationToken)
    {
        var request = BuildRequest(address, command, length, data.Span);
        return ExchangeAsync(
            (stream, token) => ExchangeFrameAsync(stream, request, command, length, token),
            cancellationToken);
    }

    private byte[] BuildRequest(
        uint address,
        byte command,
        ushort length,
        ReadOnlySpan<byte> data)
    {
        var request = new byte[HeaderSize + data.Length + (command == WriteCommand ? CrcSize : 0)];
        request[0] = 0x0D;
        request[1] = 0x0A;
        request[2] = Address;
        request[3] = command;
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(4, 4), address);
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(8, 2), length);
        data.CopyTo(request.AsSpan(HeaderSize));
        return request;
    }

    private async Task<byte[]> ExchangeFrameAsync(
        NetworkStream stream,
        byte[] request,
        byte command,
        ushort length,
        CancellationToken cancellationToken)
    {
        Crc16Modbus.Append(request.AsSpan(10, 2), request.AsSpan(2, 8));
        if (command == WriteCommand)
        {
            var dataLength = request.Length - HeaderSize - CrcSize;
            Crc16Modbus.Append(
                request.AsSpan(request.Length - CrcSize),
                request.AsSpan(HeaderSize, dataLength));
        }

        await WriteFrameAsync(stream, request, cancellationToken).ConfigureAwait(false);
        var header = await ReadFrameAsync(stream, HeaderSize, cancellationToken).ConfigureAwait(false);
        ValidateResponseHeader(request, header);

        if (header[3] == (command | 0x80))
        {
            // Native Siam error frames contain two additional bytes.
            await ReadFrameAsync(stream, 2, cancellationToken).ConfigureAwait(false);
            throw new SiamException(command);
        }

        if (command == WriteCommand)
            return [];

        var dataAndCrc = await ReadFrameAsync(stream, length + CrcSize, cancellationToken).ConfigureAwait(false);
        if (!Crc16Modbus.IsValid(dataAndCrc))
            throw new InvalidDataException("The Siam response data CRC is invalid.");
        return dataAndCrc.AsSpan(0, length).ToArray();
    }

    private void ValidateResponseHeader(byte[] request, byte[] response)
    {
        if (response[0] != 0x0D || response[1] != 0x0A)
            throw new InvalidDataException("The Siam response start marker is invalid.");
        if (response[2] != Address || !response.AsSpan(4, 6).SequenceEqual(request.AsSpan(4, 6)))
            throw new InvalidDataException("The Siam response header does not match the request.");
        if (response[3] != request[3] && response[3] != (request[3] | 0x80))
            throw new InvalidDataException("The Siam response command does not match the request.");
        if (!Crc16Modbus.IsValid(response.AsSpan(2, 10)))
            throw new InvalidDataException("The Siam response header CRC is invalid.");
    }

    private static void ValidateAddressRange(uint address, long length)
    {
        if (length < 0 || (ulong)address + (ulong)length > (ulong)uint.MaxValue + 1)
            throw new ArgumentOutOfRangeException(nameof(address), "The memory range exceeds the Siam address space.");
    }
}
