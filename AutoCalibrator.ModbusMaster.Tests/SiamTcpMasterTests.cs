using System.Buffers.Binary;

namespace AutoCalibrator.ModbusMaster.Tests;

public sealed class SiamTcpMasterTests
{
    [Fact]
    public async Task ReadMemory_SplitsBlocksAndValidatesFrames()
    {
        var blockSizes = new[] { 26, 26, 8 };
        await using var server = new TcpTestServer(async stream =>
        {
            var offset = 0;
            foreach (var blockSize in blockSizes)
            {
                var request = await ProtocolTestHelpers.ReadExactlyAsync(stream, 12);
                Assert.Equal(new byte[] { 0x0D, 0x0A, 0x07, 0x01 }, request.AsSpan(0, 4).ToArray());
                Assert.Equal((uint)(0x100 + offset), BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(4, 4)));
                Assert.Equal((ushort)blockSize, BinaryPrimitives.ReadUInt16LittleEndian(request.AsSpan(8, 2)));
                ProtocolTestHelpers.AssertValidCrc(request.AsSpan(2, 10));

                var data = Enumerable.Range(offset, blockSize).Select(value => (byte)value).ToArray();
                var response = ProtocolTestHelpers.SiamReadResponse(request, data);
                await ProtocolTestHelpers.WriteFragmentedAsync(stream, response);
                offset += blockSize;
            }
        });
        await using var master = new SiamTcpMaster("127.0.0.1", server.Port, 0x07);
        await master.ConnectAsync();

        var result = await master.ReadMemoryAsync(0x100, 60);

        Assert.Equal(Enumerable.Range(0, 60).Select(value => (byte)value).ToArray(), result);
        await server.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task WriteMemory_SplitsBlocksAndWritesPayloadWithCrc()
    {
        var source = Enumerable.Range(0, 30).Select(value => (byte)(0xA0 + value)).ToArray();
        var blockSizes = new[] { 26, 4 };
        await using var server = new TcpTestServer(async stream =>
        {
            var offset = 0;
            foreach (var blockSize in blockSizes)
            {
                var request = await ProtocolTestHelpers.ReadExactlyAsync(stream, 12 + blockSize + 2);
                Assert.Equal(new byte[] { 0x0D, 0x0A, 0x07, 0x02 }, request.AsSpan(0, 4).ToArray());
                Assert.Equal((uint)(0x200 + offset), BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(4, 4)));
                Assert.Equal((ushort)blockSize, BinaryPrimitives.ReadUInt16LittleEndian(request.AsSpan(8, 2)));
                ProtocolTestHelpers.AssertValidCrc(request.AsSpan(2, 10));
                Assert.Equal(source.AsSpan(offset, blockSize).ToArray(), request.AsSpan(12, blockSize).ToArray());
                ProtocolTestHelpers.AssertValidCrc(request.AsSpan(12));

                await ProtocolTestHelpers.WriteFragmentedAsync(stream, ProtocolTestHelpers.SiamWriteResponse(request));
                offset += blockSize;
            }
        });
        await using var master = new SiamTcpMaster("127.0.0.1", server.Port, 0x07);
        await master.ConnectAsync();

        await master.WriteMemoryAsync(0x200, source);

        await server.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ReadMemory_ErrorResponse_ThrowsSiamException()
    {
        await using var server = new TcpTestServer(async stream =>
        {
            var request = await ProtocolTestHelpers.ReadExactlyAsync(stream, 12);
            var response = request.ToArray();
            response[3] |= 0x80;
            var headerWithCrc = ProtocolTestHelpers.AddCrc(response.AsSpan(2, 8).ToArray());
            headerWithCrc.CopyTo(response.AsSpan(2, 10));
            await ProtocolTestHelpers.WriteFragmentedAsync(stream, ProtocolTestHelpers.AddCrc(response));
        });
        await using var master = new SiamTcpMaster("127.0.0.1", server.Port, 0x07);
        await master.ConnectAsync();

        await Assert.ThrowsAsync<SiamException>(() => master.ReadMemoryAsync(0x100, 1));

        await server.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    }
}
