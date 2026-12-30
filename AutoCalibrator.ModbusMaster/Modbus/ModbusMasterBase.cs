using System.Buffers.Binary;

namespace AutoCalibrator.ModbusMaster;

/// <summary>
/// Function-level Modbus master implementation independent of the TCP framing.
/// </summary>
public abstract class ModbusMasterBase : TcpMasterBase, IModbusMaster
{
    private const byte ReadHoldingRegisters = 0x03;
    private const byte WriteMultipleRegisters = 0x10;
    private const byte ReadWriteMultipleRegisters = 0x17;

    protected ModbusMasterBase(string host, int port, byte address, TimeSpan? timeout = null)
        : base(host, port, address, timeout)
    {
    }

    public Task<ushort[]> ReadHoldingRegistersAsync(
        ushort startAddress,
        ushort quantity,
        CancellationToken cancellationToken = default)
    {
        ValidateRead(startAddress, quantity);
        var pdu = new byte[5];
        pdu[0] = ReadHoldingRegisters;
        BinaryPrimitives.WriteUInt16BigEndian(pdu.AsSpan(1, 2), startAddress);
        BinaryPrimitives.WriteUInt16BigEndian(pdu.AsSpan(3, 2), quantity);
        return ReadRegistersAsync(pdu, quantity, cancellationToken);
    }

    public Task WriteMultipleRegistersAsync(
        ushort startAddress,
        ReadOnlyMemory<ushort> values,
        CancellationToken cancellationToken = default)
    {
        ValidateWrite(startAddress, values.Length, 123);
        var byteCount = checked((byte)(values.Length * 2));
        var pdu = new byte[6 + byteCount];
        pdu[0] = WriteMultipleRegisters;
        BinaryPrimitives.WriteUInt16BigEndian(pdu.AsSpan(1, 2), startAddress);
        BinaryPrimitives.WriteUInt16BigEndian(pdu.AsSpan(3, 2), (ushort)values.Length);
        pdu[5] = byteCount;
        WriteValues(values.Span, pdu.AsSpan(6));
        return WriteRegistersAsync(pdu, startAddress, (ushort)values.Length, cancellationToken);
    }

    public Task<ushort[]> ReadWriteMultipleRegistersAsync(
        ushort readAddress,
        ushort readQuantity,
        ushort writeAddress,
        ReadOnlyMemory<ushort> writeValues,
        CancellationToken cancellationToken = default)
    {
        ValidateRead(readAddress, readQuantity);
        ValidateWrite(writeAddress, writeValues.Length, 121);
        var byteCount = checked((byte)(writeValues.Length * 2));
        var pdu = new byte[10 + byteCount];
        pdu[0] = ReadWriteMultipleRegisters;
        BinaryPrimitives.WriteUInt16BigEndian(pdu.AsSpan(1, 2), readAddress);
        BinaryPrimitives.WriteUInt16BigEndian(pdu.AsSpan(3, 2), readQuantity);
        BinaryPrimitives.WriteUInt16BigEndian(pdu.AsSpan(5, 2), writeAddress);
        BinaryPrimitives.WriteUInt16BigEndian(pdu.AsSpan(7, 2), (ushort)writeValues.Length);
        pdu[9] = byteCount;
        WriteValues(writeValues.Span, pdu.AsSpan(10));
        return ReadRegistersAsync(pdu, readQuantity, cancellationToken);
    }

    /// <summary>
    /// Sends a PDU and returns the response PDU without an MBAP header, RTU address, or CRC.
    /// </summary>
    protected abstract Task<byte[]> SendRequestAsync(
        ReadOnlyMemory<byte> pdu,
        CancellationToken cancellationToken);

    private async Task<ushort[]> ReadRegistersAsync(
        byte[] pdu,
        ushort quantity,
        CancellationToken cancellationToken)
    {
        var response = await SendRequestAsync(pdu, cancellationToken).ConfigureAwait(false);
        ValidateFunction(response, pdu[0]);
        var byteCount = quantity * 2;
        if (response.Length != byteCount + 2 || response[1] != byteCount)
            throw new InvalidDataException("The Modbus response byte count does not match the request.");

        var result = new ushort[quantity];
        for (var index = 0; index < result.Length; index++)
            result[index] = BinaryPrimitives.ReadUInt16BigEndian(response.AsSpan(2 + index * 2, 2));
        return result;
    }

    private async Task WriteRegistersAsync(
        byte[] pdu,
        ushort startAddress,
        ushort quantity,
        CancellationToken cancellationToken)
    {
        var response = await SendRequestAsync(pdu, cancellationToken).ConfigureAwait(false);
        ValidateFunction(response, pdu[0]);
        if (response.Length != 5
            || BinaryPrimitives.ReadUInt16BigEndian(response.AsSpan(1, 2)) != startAddress
            || BinaryPrimitives.ReadUInt16BigEndian(response.AsSpan(3, 2)) != quantity)
        {
            throw new InvalidDataException("The Modbus write response does not match the request.");
        }
    }

    private static void ValidateFunction(byte[] response, byte requestFunction)
    {
        if (response.Length < 2)
            throw new InvalidDataException("The Modbus response PDU is too short.");
        if (response[0] == (requestFunction | 0x80))
        {
            if (response.Length != 2)
                throw new InvalidDataException("The Modbus exception response has an invalid length.");
            throw new ModbusException(requestFunction, response[1]);
        }
        if (response[0] != requestFunction)
            throw new InvalidDataException("The Modbus response function code does not match the request.");
    }

    private static void ValidateRead(ushort startAddress, ushort quantity)
    {
        if (quantity is < 1 or > 125)
            throw new ArgumentOutOfRangeException(nameof(quantity), "Read quantity must be between 1 and 125.");
        ValidateAddressRange(startAddress, quantity);
    }

    private static void ValidateWrite(ushort startAddress, int quantity, int maximum)
    {
        if (quantity < 1 || quantity > maximum)
            throw new ArgumentOutOfRangeException(nameof(quantity), $"Write quantity must be between 1 and {maximum}.");
        ValidateAddressRange(startAddress, quantity);
    }

    private static void ValidateAddressRange(ushort startAddress, int quantity)
    {
        if (startAddress + quantity > 65536)
            throw new ArgumentOutOfRangeException(nameof(startAddress), "The register range exceeds address 0xFFFF.");
    }

    private static void WriteValues(ReadOnlySpan<ushort> values, Span<byte> destination)
    {
        for (var index = 0; index < values.Length; index++)
            BinaryPrimitives.WriteUInt16BigEndian(destination.Slice(index * 2, 2), values[index]);
    }
}
