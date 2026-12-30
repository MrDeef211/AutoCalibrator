using System.Buffers.Binary;
using AutoCalibrator.ModbusMaster.Connection;

namespace AutoCalibrator.ModbusMaster;

/// <summary>
/// Siam master based on the SsCore framing: commands 0x01 (read bytes) and 0x02 (write bytes).
/// Addresses and lengths in Siam are byte-based, not Modbus register-based.
/// </summary>
public sealed class SiamMaster
{
    public const byte ReadCommand = 0x01;
    public const byte WriteCommand = 0x02;
    public const int HeaderSize = 12;
    public const int MaxDataSize = 4096 - HeaderSize - 2;

    private const byte MarkerFirst = 0x0D;
    private const byte MarkerSecond = 0x0A;

    private readonly ICommunicationBus _bus;
    private readonly TimeSpan _responseTimeout;
    private readonly int _maxTransferSize;
    private readonly SemaphoreSlim _exchangeLock = new(1, 1);

    public SiamMaster(ICommunicationBus bus, TimeSpan? responseTimeout = null, int maxTransferSize = MaxDataSize)
    {
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        if (responseTimeout is { } timeoutValue && timeoutValue <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(responseTimeout), "Response timeout must be positive.");
        if (maxTransferSize is < 1 or > MaxDataSize)
            throw new ArgumentOutOfRangeException(nameof(maxTransferSize), $"Transfer size must be in the range 1..{MaxDataSize}.");

        _responseTimeout = responseTimeout ?? TimeSpan.FromSeconds(1);
        _maxTransferSize = maxTransferSize;
    }

    public async Task<byte[]> ReadMemoryAsync(
        byte deviceAddress,
        uint address,
        uint length,
        CancellationToken cancellationToken = default)
    {
        ValidateRange(address, length);
        byte[] result = new byte[(int)length];

        await _exchangeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var timeoutCts = CreateTimeoutSource(cancellationToken);
            int offset = 0;
            while (offset < result.Length)
            {
                int chunkLength = Math.Min(_maxTransferSize, result.Length - offset);
                byte[] request = BuildRequest(deviceAddress, ReadCommand, address + (uint)offset, (ushort)chunkLength, ReadOnlySpan<byte>.Empty);
                await _bus.WriteAsync(request, timeoutCts.Token).ConfigureAwait(false);

                byte[] header = await ReadResponseHeaderAsync(request, deviceAddress, ReadCommand, timeoutCts.Token).ConfigureAwait(false);
                byte[] payloadAndCrc = await ReadExactAsync(chunkLength + 2, timeoutCts.Token).ConfigureAwait(false);
                if (!ModbusCrc.IsValid(payloadAndCrc))
                {
                    throw new SiamProtocolException(
                        "Siam read data CRC mismatch.",
                        deviceAddress,
                        ReadCommand,
                        Combine(header, payloadAndCrc));
                }

                payloadAndCrc.AsMemory(0, chunkLength).CopyTo(result.AsMemory(offset));
                offset += chunkLength;
            }

            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Siam response from device {deviceAddress} timed out.");
        }
        finally
        {
            _exchangeLock.Release();
        }
    }

    public async Task WriteMemoryAsync(
        byte deviceAddress,
        uint address,
        ReadOnlyMemory<byte> data,
        CancellationToken cancellationToken = default)
    {
        if (data.IsEmpty)
            throw new ArgumentException("Data to write must not be empty.", nameof(data));
        ValidateRange(address, (uint)data.Length);

        await _exchangeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var timeoutCts = CreateTimeoutSource(cancellationToken);
            int offset = 0;
            while (offset < data.Length)
            {
                int chunkLength = Math.Min(_maxTransferSize, data.Length - offset);
                byte[] request = BuildRequest(
                    deviceAddress,
                    WriteCommand,
                    address + (uint)offset,
                    (ushort)chunkLength,
                    data.Span.Slice(offset, chunkLength));

                await _bus.WriteAsync(request, timeoutCts.Token).ConfigureAwait(false);
                await ReadResponseHeaderAsync(request, deviceAddress, WriteCommand, timeoutCts.Token).ConfigureAwait(false);
                offset += chunkLength;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Siam response from device {deviceAddress} timed out.");
        }
        finally
        {
            _exchangeLock.Release();
        }
    }

    private static byte[] BuildRequest(
        byte deviceAddress,
        byte command,
        uint address,
        ushort length,
        ReadOnlySpan<byte> payload)
    {
        int extraLength = command == WriteCommand ? payload.Length + 2 : 0;
        byte[] frame = new byte[HeaderSize + extraLength];
        frame[0] = MarkerFirst;
        frame[1] = MarkerSecond;
        frame[2] = deviceAddress;
        frame[3] = command;
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4, 4), address);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(8, 2), length);

        // Header CRC covers bytes 2..9 and is stored at 10..11.
        ushort headerCrc = ModbusCrc.Compute(frame.AsSpan(2, 8));
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(10, 2), headerCrc);

        if (extraLength > 0)
        {
            payload.CopyTo(frame.AsSpan(HeaderSize));
            ushort dataCrc = ModbusCrc.Compute(frame.AsSpan(HeaderSize, payload.Length));
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(HeaderSize + payload.Length, 2), dataCrc);
        }

        return frame;
    }

    private async Task<byte[]> ReadResponseHeaderAsync(
        byte[] request,
        byte deviceAddress,
        byte expectedCommand,
        CancellationToken cancellationToken)
    {
        // SsCore locates a response by its CR LF marker.
        byte previous = 0;
        while (true)
        {
            byte current = (await ReadExactAsync(1, cancellationToken).ConfigureAwait(false))[0];
            if (previous == MarkerFirst && current == MarkerSecond)
                break;
            previous = current;
        }

        byte[] header = new byte[HeaderSize];
        header[0] = MarkerFirst;
        header[1] = MarkerSecond;
        byte[] remainder = await ReadExactAsync(HeaderSize - 2, cancellationToken).ConfigureAwait(false);
        remainder.CopyTo(header, 2);

        if ((header[3] & 0x80) != 0)
        {
            byte[] errorTail = await ReadExactAsync(2, cancellationToken).ConfigureAwait(false);
            byte[] errorFrame = Combine(header, errorTail);
            throw new SiamProtocolException(
                $"Siam error response for command 0x{(byte)(header[3] & 0x7F):X2}.",
                deviceAddress,
                expectedCommand,
                errorFrame);
        }

        // The device echoes bytes 2..11 of the request header and preserves their CRC.
        if (!header.AsSpan(2, 10).SequenceEqual(request.AsSpan(2, 10)))
        {
            throw new SiamProtocolException(
                "Siam response header does not match the request.",
                deviceAddress,
                expectedCommand,
                header);
        }

        if (ModbusCrc.Compute(header.AsSpan(2, 10)) != 0)
        {
            throw new SiamProtocolException(
                "Siam response header CRC mismatch.",
                deviceAddress,
                expectedCommand,
                header);
        }

        return header;
    }

    private static void ValidateRange(uint address, uint length)
    {
        if (length == 0 || length > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(length), "Length must be between 1 and Int32.MaxValue.");
        if ((ulong)address + length > 0x1_0000_0000UL)
            throw new ArgumentOutOfRangeException(nameof(length), "Address range exceeds the 32-bit Siam address space.");
    }

    private CancellationTokenSource CreateTimeoutSource(CancellationToken cancellationToken)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(_responseTimeout);
        return cts;
    }

    private async Task<byte[]> ReadExactAsync(int count, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[count];
        int offset = 0;
        while (offset < count)
        {
            int read = await _bus.ReadAsync(buffer.AsMemory(offset, count - offset), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                throw new SiamProtocolException("Transport stream ended before the response was received.");
            offset += read;
        }
        return buffer;
    }

    private static byte[] Combine(byte[] first, byte[] second)
    {
        byte[] result = new byte[first.Length + second.Length];
        first.CopyTo(result, 0);
        second.CopyTo(result, first.Length);
        return result;
    }
}
