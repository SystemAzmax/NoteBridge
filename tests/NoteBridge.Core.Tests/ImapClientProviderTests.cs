using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using MailKit.Net.Imap;
using MailKit.Security;
using NoteBridge.Core.Notes;

namespace NoteBridge.Core.Tests;

/// <summary>この PC の中だけで動く、偽の IMAP サーバーで確かめる (本物のサーバーにはつながない)</summary>
public sealed class ImapClientProviderTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task 切断は_LOGOUTに返事が無くても_決めた時間で終わる(bool repliesToLogout)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var serving = ServeAsync(listener, repliesToLogout, stop.Token);
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var provider = new ImapClientProvider(async ct =>
        {
            var client = new ImapClient();
            await client.ConnectAsync("127.0.0.1", port, SecureSocketOptions.None, ct);
            return client;
        })
        {
            DisconnectTimeout = TimeSpan.FromSeconds(1),
        };
        var client = await provider.GetClientAsync(stop.Token);
        client.IsConnected.Should().BeTrue();

        var stopwatch = Stopwatch.StartNew();
        await provider.DisconnectAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        if (repliesToLogout)
        {
            stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1), "返事が来れば待たない");
        }
        client.IsConnected.Should().BeFalse();
        stop.Cancel();
        (await serving).Should().BeTrue("LOGOUT は送る");
    }

    /// <summary>1 つの接続に答える。LOGOUT を受け取ったら true</summary>
    private static async Task<bool> ServeAsync(TcpListener listener, bool repliesToLogout, CancellationToken cancellationToken)
    {
        var receivedLogout = false;
        try
        {
            using var connection = await listener.AcceptTcpClientAsync(cancellationToken);
            await using var stream = connection.GetStream();
            using var reader = new StreamReader(stream);
            await using var writer = new StreamWriter(stream) { NewLine = "\r\n", AutoFlush = true };
            await writer.WriteLineAsync("* OK [CAPABILITY IMAP4rev1] ready");
            while (await reader.ReadLineAsync(cancellationToken) is { } line)
            {
                var parts = line.Split(' ');
                if (parts[1] == "LOGOUT")
                {
                    receivedLogout = true;
                    if (!repliesToLogout)
                    {
                        continue;
                    }
                    await writer.WriteLineAsync("* BYE logging out");
                    await writer.WriteLineAsync($"{parts[0]} OK done");
                    return true; // 本物のサーバーと同じように、答えたら切断する
                }
                if (parts[1] == "CAPABILITY")
                {
                    await writer.WriteLineAsync("* CAPABILITY IMAP4rev1");
                }
                await writer.WriteLineAsync($"{parts[0]} OK done");
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            // 切断された
        }
        return receivedLogout;
    }
}
