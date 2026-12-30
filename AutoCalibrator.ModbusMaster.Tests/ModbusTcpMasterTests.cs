namespace AutoCalibrator.ModbusMaster.Tests;

public sealed class ModbusTcpMasterTests
{
    [Fact]
    public async Task ReadHoldingRegisters_BuildsMbapRequestAndParsesResponse()
    {
        await using var server = new TcpTestServer(async stream =>
        {
            var request = await ProtocolTestHelpers.ReadExactlyAsync(stream, 12);
            Assert.Equal(
                new byte[] { 0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x11, 0x03, 0x00, 0x6B, 0x00, 0x03 },
                request);
            var response = new byte[]
            {
                0x00, 0x01, 0x00, 0x00, 0x00, 0x09, 0x11,
                0x03, 0x06, 0x00, 0x01, 0x00, 0x02, 0x00, 0x03,
            };
            await ProtocolTestHelpers.WriteFragmentedAsync(stream, response);
        });
        await using var master = new ModbusTcpMaster("127.0.0.1", server.Port, 0x11);
        await master.ConnectAsync();

        var result = await master.ReadHoldingRegistersAsync(0x006B, 3);

        Assert.Equal(new ushort[] { 1, 2, 3 }, result);
        await server.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task WriteMultipleRegisters_BuildsMbapRequestAndValidatesEcho()
    {
        await using var server = new TcpTestServer(async stream =>
        {
            var request = await ProtocolTestHelpers.ReadExactlyAsync(stream, 17);
            Assert.Equal(
                new byte[]
                {
                    0x00, 0x01, 0x00, 0x00, 0x00, 0x0B, 0x11,
                    0x10, 0x00, 0x6B, 0x00, 0x02, 0x04, 0x00, 0x0A, 0x01, 0x02,
                },
                request);
            var response = new byte[]
            {
                0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x11,
                0x10, 0x00, 0x6B, 0x00, 0x02,
            };
            await ProtocolTestHelpers.WriteFragmentedAsync(stream, response);
        });
        await using var master = new ModbusTcpMaster("127.0.0.1", server.Port, 0x11);
        await master.ConnectAsync();

        await master.WriteMultipleRegistersAsync(0x006B, new ushort[] { 0x000A, 0x0102 });

        await server.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ReadWriteMultipleRegisters_BuildsMbapRequestAndParsesResponse()
    {
        await using var server = new TcpTestServer(async stream =>
        {
            var request = await ProtocolTestHelpers.ReadExactlyAsync(stream, 19);
            Assert.Equal(
                new byte[]
                {
                    0x00, 0x01, 0x00, 0x00, 0x00, 0x0D, 0x11,
                    0x17, 0x00, 0x04, 0x00, 0x02, 0x00, 0x08, 0x00, 0x01, 0x02, 0x12, 0x34,
                },
                request);
            var response = new byte[]
            {
                0x00, 0x01, 0x00, 0x00, 0x00, 0x07, 0x11,
                0x17, 0x04, 0x22, 0x11, 0x33, 0x44,
            };
            await ProtocolTestHelpers.WriteFragmentedAsync(stream, response);
        });
        await using var master = new ModbusTcpMaster("127.0.0.1", server.Port, 0x11);
        await master.ConnectAsync();

        var result = await master.ReadWriteMultipleRegistersAsync(4, 2, 8, new ushort[] { 0x1234 });

        Assert.Equal(new ushort[] { 0x2211, 0x3344 }, result);
        await server.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    }
}
