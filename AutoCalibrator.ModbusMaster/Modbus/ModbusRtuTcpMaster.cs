using System.Net.Sockets;

namespace AutoCalibrator.ModbusMaster;

/// <summary>
/// Modbus RTU master carried over a raw TCP stream. RTU CRC is preserved;
/// the RTU silent intervals are not applied to TCP exchanges.
/// </summary>
public sealed class ModbusRtuTcpMaster : ModbusMasterBase
{
    public ModbusRtuTcpMaster(string host, int port, byte slaveAddress = 1, TimeSpan? timeout = null)
        : base(host, port, slaveAddress, timeout)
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
        var request = new byte[pdu.Length + 3];
        request[0] = Address;
        pdu.CopyTo(request.AsMemory(1));
        Crc16Modbus.Append(request.AsSpan(request.Length - 2), request.AsSpan(0, request.Length - 2));
        await WriteFrameAsync(stream, request, cancellationToken).ConfigureAwait(false);

        var prefix = await ReadFrameAsync(stream, 2, cancellationToken).ConfigureAwait(false);
        if (prefix[0] != Address)
            throw new InvalidDataException("The RTU response slave address does not match the request.");

        byte[] response;
        if ((prefix[1] & 0x80) != 0)
        {
            var rest = await ReadFrameAsync(stream, 3, cancellationToken).ConfigureAwait(false);
            response = Combine(prefix, rest);
        }
        else
        {
            switch (prefix[1])
            {
                case 0x03:
                case 0x17:
                {
                    var byteCountFrame = await ReadFrameAsync(stream, 1, cancellationToken).ConfigureAwait(false);
                    var rest = await ReadFrameAsync(stream, byteCountFrame[0] + 2, cancellationToken)
                        .ConfigureAwait(false);
                    response = Combine(prefix, byteCountFrame, rest);
                    break;
                }
                case 0x10:
                {
                    var rest = await ReadFrameAsync(stream, 6, cancellationToken).ConfigureAwait(false);
                    response = Combine(prefix, rest);
                    break;
                }
                default:
                    throw new InvalidDataException("The RTU response contains an unsupported function code.");
            }
        }

        if (!Crc16Modbus.IsValid(response))
            throw new InvalidDataException("The RTU response CRC is invalid.");

        return response.AsSpan(1, response.Length - 3).ToArray();
    }

    private static byte[] Combine(params byte[][] parts)
    {
        var length = 0;
        foreach (var part in parts)
            length += part.Length;
        var result = new byte[length];
        var offset = 0;
        foreach (var part in parts)
        {
            part.CopyTo(result, offset);
            offset += part.Length;
        }
        return result;
    }
}
