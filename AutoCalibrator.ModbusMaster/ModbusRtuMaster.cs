using System.Buffers.Binary;
using AutoCalibrator.ModbusMaster.Connection;

namespace AutoCalibrator.ModbusMaster;

/// <summary>
/// Modbus RTU master. Register addresses and quantities are expressed in 16-bit registers.
/// </summary>
public sealed class ModbusRtuMaster(ICommunicationBus bus, TimeSpan? responseTimeout = null)
{
    public const byte ReadHoldingRegistersFunction = 0x03;
    public const byte WriteMultipleRegistersFunction = 0x10;
    public const byte ReadWriteMultipleRegistersFunction = 0x17;

    public const ushort MaxReadRegisters = 125;
    public const ushort MaxWriteRegisters = 123;
    public const ushort MaxReadWriteRegistersWrite = 121;

    private readonly ICommunicationBus _bus = bus ?? throw new ArgumentNullException(nameof(bus));
    private readonly TimeSpan _responseTimeout = ValidateTimeout(responseTimeout);
    private readonly SemaphoreSlim _exchangeLock = new(1, 1);

    public async Task<ushort[]> ReadHoldingRegistersAsync(
        byte slaveId,
        ushort startAddress,
        ushort count,
        CancellationToken cancellationToken = default)
    {
        ValidateSlave(slaveId);
        ValidateRange(startAddress, count, MaxReadRegisters);

        byte[] request = new byte[8];
        request[0] = slaveId;
        request[1] = ReadHoldingRegistersFunction;
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(2, 2), startAddress);
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(4, 2), count);
        ModbusCrc.Append(request);

        await _exchangeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var timeoutCts = CreateTimeoutSource(cancellationToken);
            await _bus.WriteAsync(request, timeoutCts.Token).ConfigureAwait(false);
            byte[] data = await ReadRegisterDataAsync(slaveId, ReadHoldingRegistersFunction, count * 2, timeoutCts.Token).ConfigureAwait(false);
            return ToRegisters(data);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Modbus response from slave {slaveId} timed out.");
        }
        finally
        {
            _exchangeLock.Release();
        }
    }

    public async Task WriteMultipleRegistersAsync(
        byte slaveId,
        ushort startAddress,
        IReadOnlyList<ushort> values,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        ValidateSlave(slaveId);
        if (values.Count is < 1 || values.Count > MaxWriteRegisters)
            throw new ArgumentOutOfRangeException(nameof(values), $"Register count must be between 1 and {MaxWriteRegisters}.");
        ValidateAddressSpace(startAddress, values.Count);

        byte[] data = FromRegisters(values);
        byte[] request = new byte[9 + data.Length];
        request[0] = slaveId;
        request[1] = WriteMultipleRegistersFunction;
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(2, 2), startAddress);
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(4, 2), (ushort)values.Count);
        request[6] = (byte)data.Length;
        data.CopyTo(request.AsSpan(7));
        ModbusCrc.Append(request);

        await _exchangeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var timeoutCts = CreateTimeoutSource(cancellationToken);
            await _bus.WriteAsync(request, timeoutCts.Token).ConfigureAwait(false);
            byte[] response = await ReadFixedResponseAsync(slaveId, WriteMultipleRegistersFunction, 8, timeoutCts.Token).ConfigureAwait(false);

            ushort echoAddress = BinaryPrimitives.ReadUInt16BigEndian(response.AsSpan(2, 2));
            ushort echoCount = BinaryPrimitives.ReadUInt16BigEndian(response.AsSpan(4, 2));
            if (echoAddress != startAddress || echoCount != values.Count)
            {
                throw new ModbusProtocolException(
                    "Write response echo does not match the requested address or quantity.",
                    slaveId,
                    WriteMultipleRegistersFunction);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Modbus response from slave {slaveId} timed out.");
        }
        finally
        {
            _exchangeLock.Release();
        }
    }

    public async Task<ushort[]> ReadWriteMultipleRegistersAsync(
        byte slaveId,
        ushort readStartAddress,
        ushort readCount,
        ushort writeStartAddress,
        IReadOnlyList<ushort> values,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        ValidateSlave(slaveId);
        ValidateRange(readStartAddress, readCount, MaxReadRegisters);
        if (values.Count is < 1 || values.Count > MaxReadWriteRegistersWrite)
        {
            throw new ArgumentOutOfRangeException(
                nameof(values),
                $"Write register count must be between 1 and {MaxReadWriteRegistersWrite}.");
        }
        ValidateAddressSpace(writeStartAddress, values.Count);

        byte[] writeData = FromRegisters(values);
        byte[] request = new byte[13 + writeData.Length];
        request[0] = slaveId;
        request[1] = ReadWriteMultipleRegistersFunction;
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(2, 2), readStartAddress);
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(4, 2), readCount);
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(6, 2), writeStartAddress);
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(8, 2), (ushort)values.Count);
        request[10] = (byte)writeData.Length;
        writeData.CopyTo(request.AsSpan(11));
        ModbusCrc.Append(request);

        await _exchangeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var timeoutCts = CreateTimeoutSource(cancellationToken);
            await _bus.WriteAsync(request, timeoutCts.Token).ConfigureAwait(false);
            byte[] data = await ReadRegisterDataAsync(slaveId, ReadWriteMultipleRegistersFunction, readCount * 2, timeoutCts.Token).ConfigureAwait(false);
            return ToRegisters(data);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Modbus response from slave {slaveId} timed out.");
        }
        finally
        {
            _exchangeLock.Release();
        }
    }

    private async Task<byte[]> ReadRegisterDataAsync(
        byte slaveId,
        byte function,
        int expectedByteCount,
        CancellationToken cancellationToken)
    {
        byte[] header = await ReadExactAsync(2, cancellationToken).ConfigureAwait(false);
        byte[] prefix = await CheckHeaderAndHandleExceptionAsync(header, slaveId, function, cancellationToken).ConfigureAwait(false);

        byte byteCount = (await ReadExactAsync(1, cancellationToken).ConfigureAwait(false))[0];
        byte[] tail = await ReadExactAsync(byteCount + 2, cancellationToken).ConfigureAwait(false);
        byte[] response = new byte[prefix.Length + 1 + tail.Length];
        prefix.CopyTo(response, 0);
        response[prefix.Length] = byteCount;
        tail.CopyTo(response.AsSpan(prefix.Length + 1));

        ValidateCrc(response, slaveId, function);
        if (byteCount != expectedByteCount)
        {
            throw new ModbusProtocolException(
                $"Unexpected byte count {byteCount}, expected {expectedByteCount}.",
                slaveId,
                function);
        }
        return response[3..^2];
    }

    private async Task<byte[]> ReadFixedResponseAsync(
        byte slaveId,
        byte function,
        int expectedLength,
        CancellationToken cancellationToken)
    {
        byte[] header = await ReadExactAsync(2, cancellationToken).ConfigureAwait(false);
        byte[] prefix = await CheckHeaderAndHandleExceptionAsync(header, slaveId, function, cancellationToken).ConfigureAwait(false);
        int remaining = expectedLength - prefix.Length;
        byte[] tail = await ReadExactAsync(remaining, cancellationToken).ConfigureAwait(false);
        byte[] response = new byte[expectedLength];
        prefix.CopyTo(response, 0);
        tail.CopyTo(response.AsSpan(prefix.Length));
        ValidateCrc(response, slaveId, function);
        return response;
    }

    private async Task<byte[]> CheckHeaderAndHandleExceptionAsync(
        byte[] header,
        byte slaveId,
        byte expectedFunction,
        CancellationToken cancellationToken)
    {
        if (header[0] != slaveId)
        {
            throw new ModbusProtocolException(
                $"Unexpected slave id {header[0]}, expected {slaveId}.",
                slaveId,
                expectedFunction);
        }

        if (header[1] == (byte)(expectedFunction | 0x80))
        {
            byte[] exceptionTail = await ReadExactAsync(3, cancellationToken).ConfigureAwait(false);
            byte[] frame = new byte[5];
            header.CopyTo(frame, 0);
            exceptionTail.CopyTo(frame, 2);
            ValidateCrc(frame, slaveId, expectedFunction);
            throw new ModbusProtocolException(
                $"Modbus exception {exceptionTail[0]} for function 0x{expectedFunction:X2}.",
                slaveId,
                expectedFunction,
                exceptionTail[0]);
        }

        if (header[1] != expectedFunction)
        {
            throw new ModbusProtocolException(
                $"Unexpected function 0x{header[1]:X2}, expected 0x{expectedFunction:X2}.",
                slaveId,
                expectedFunction);
        }

        return header;
    }

    private static void ValidateCrc(byte[] response, byte slaveId, byte function)
    {
        if (!ModbusCrc.IsValid(response))
            throw new ModbusProtocolException("Response CRC mismatch.", slaveId, function);
    }

    private static ushort[] ToRegisters(byte[] data)
    {
        ushort[] result = new ushort[data.Length / 2];
        for (int i = 0; i < result.Length; i++)
            result[i] = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(i * 2, 2));
        return result;
    }

    private static byte[] FromRegisters(IReadOnlyList<ushort> values)
    {
        byte[] result = new byte[values.Count * 2];
        for (int i = 0; i < values.Count; i++)
            BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(i * 2, 2), values[i]);
        return result;
    }

    private static void ValidateRange(ushort startAddress, ushort count, ushort maxCount)
    {
        if (count is < 1 || count > maxCount)
            throw new ArgumentOutOfRangeException(nameof(count), $"Register count must be between 1 and {maxCount}.");
        ValidateAddressSpace(startAddress, count);
    }

    private static void ValidateAddressSpace(ushort startAddress, int count)
    {
        if ((long)startAddress + count > 65536)
            throw new ArgumentOutOfRangeException(nameof(count), "Address range exceeds the 16-bit Modbus address space.");
    }

    private static void ValidateSlave(byte slaveId)
    {
        if (slaveId is 0 or > 247)
            throw new ArgumentOutOfRangeException(nameof(slaveId), "Slave address must be in the range 1..247.");
    }

    private static TimeSpan ValidateTimeout(TimeSpan? timeout)
    {
        TimeSpan value = timeout ?? TimeSpan.FromSeconds(1);
        if (value <= TimeSpan.Zero || value == Timeout.InfiniteTimeSpan)
            throw new ArgumentOutOfRangeException(nameof(timeout), "Response timeout must be positive.");
        return value;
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
                throw new ModbusProtocolException("Transport stream ended before the response was received.");
            offset += read;
        }
        return buffer;
    }
}
