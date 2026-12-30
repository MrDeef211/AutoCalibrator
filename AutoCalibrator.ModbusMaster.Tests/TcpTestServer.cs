using System.Net;
using System.Net.Sockets;

namespace AutoCalibrator.ModbusMaster.Tests;

internal sealed class TcpTestServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly Task _completion;

    public TcpTestServer(Func<NetworkStream, Task> handler)
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _completion = Task.Run(async () =>
        {
            using var client = await _listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            await handler(stream);
        });
    }

    public int Port { get; }

    public Task Completion => _completion;

    public async ValueTask DisposeAsync()
    {
        _listener.Stop();
        await _completion.WaitAsync(TimeSpan.FromSeconds(5));
    }
}
