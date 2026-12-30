using System.Buffers.Binary;
using System.Net.Sockets;

namespace AutoCalibrator.ModbusMaster;

/// <summary>
/// Standard Modbus TCP master using an MBAP header.
/// </summary>
public sealed class ModbusTcpMaster : ModbusMasterBase
{
    private ushort _transactionId;

    public ModbusTcpMaster(string host, int port, byte unitId = 1, TimeSpan? timeout = null)
        : base(host, port, unitId, timeout)
    {
    }

    protected override Task<byte[]> SendRequestAsync(
        ReadOnlyMemory<byte> pdu,
        CancellationToken cancellationToken)
        => ExchangeAsync((stream, token) => ExchangePduAsync(stream, pdu, token), cancellationToken);

    private async Task<byte[]> ExchangePduAsync(
        NetworkStream stream,
        ReadOnlyMemory<byte> pdu,
        CancellationToken cancellationToken)
    {
        var transactionId = unchecked(++_transactionId);
        var request = new byte[7 + pdu.Length];
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(0, 2), transactionId);
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(2, 2), 0);
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(4, 2), checked((ushort)(pdu.Length + 1)));
        request[6] = Address;
        pdu.CopyTo(request.AsMemory(7));
        await WriteFrameAsync(stream, request, cancellationToken).ConfigureAwait(false);

        var header = await ReadFrameAsync(stream, 7, cancellationToken).ConfigureAwait(false);
        if (BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(0, 2)) != transactionId)
            throw new InvalidDataException("The MBAP transaction identifier does not match the request.");
        if (BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(2, 2)) != 0)
            throw new InvalidDataException("The MBAP protocol identifier must be zero.");
        if (header[6] != Address)
            throw new InvalidDataException("The MBAP unit identifier does not match the request.");

        var length = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(4, 2));
        if (length is < 3 or > 254)
            throw new InvalidDataException("The MBAP length field is invalid.");

        return await ReadFrameAsync(stream, length - 1, cancellationToken).ConfigureAwait(false);
    }
}
