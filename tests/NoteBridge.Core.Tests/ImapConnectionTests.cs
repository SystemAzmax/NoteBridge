using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using NoteBridge.Core.Notes;

namespace NoteBridge.Core.Tests;

/// <summary>接続の時間切れ。応答しないサーバー (TCP の接続は受けるが、TLS のやりとりを返さない) に接続する</summary>
public sealed class ImapConnectionTests : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly List<TcpClient> _accepted = [];

    public ImapConnectionTests()
    {
        _listener.Start();
        _ = AcceptAsync();
    }

    private int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    private ImapSettings Settings => new() { Host = "127.0.0.1", Port = Port, UserName = "xxxx@gmail.com" };

    [Fact]
    public async Task ConnectAsync_ThrowsTimeoutException_WhenServerDoesNotRespond()
    {
        var connect = () => ImapConnection.ConnectAsync(Settings, "password", CancellationToken.None, TimeSpan.FromSeconds(1));

        var thrown = await connect.Should().ThrowAsync<TimeoutException>();
        thrown.Which.Message.Should().Be("127.0.0.1 に 1 秒以内に接続できませんでした。");
    }

    [Fact]
    public async Task ConnectAsync_ThrowsOperationCanceled_WhenCallerCancels()
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

        var connect = () => ImapConnection.ConnectAsync(Settings, "password", cancel.Token, TimeSpan.FromSeconds(30));

        await connect.Should().ThrowAsync<OperationCanceledException>();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync();
                lock (_accepted)
                {
                    _accepted.Add(client);
                }
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // テストの終わりに止めた
        }
    }

    public void Dispose()
    {
        _listener.Stop();
        lock (_accepted)
        {
            foreach (var client in _accepted)
            {
                client.Dispose();
            }
        }
    }
}
