using MailKit.Net.Imap;

namespace NoteBridge.Core.Notes;

/// <summary>
/// IMAP の接続を持ち、切れていれば接続し直す (開発指示書 7 章の耐障害性)。
/// アプリパスワードは接続するたびに受け取り、保持しない。
/// </summary>
public sealed class ImapClientProvider : IDisposable
{
    private readonly Func<CancellationToken, Task<ImapClient>> _connect;
    private ImapClient? _client;

    /// <param name="passwordProvider">アプリパスワードを返す (資格情報マネージャーから読むなど)</param>
    public ImapClientProvider(ImapSettings imap, Func<string> passwordProvider)
    {
        ArgumentNullException.ThrowIfNull(imap);
        ArgumentNullException.ThrowIfNull(passwordProvider);
        _connect = ct => ImapConnection.ConnectAsync(imap, passwordProvider(), ct);
    }

    /// <summary>接続のしかたを差し替える (テスト用)</summary>
    internal ImapClientProvider(Func<CancellationToken, Task<ImapClient>> connect) => _connect = connect;

    /// <summary>
    /// LOGOUT の返事を待つ時間。スリープからの復帰などで接続が黙って切れていると、返事は来ない。
    /// そのとき「終了」や「保存」が長く待たされないようにする (<see cref="ImapIdleWatcher"/> と同じ)
    /// </summary>
    internal TimeSpan DisconnectTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>接続・認証済みのクライアントを返す。切れていれば接続し直す</summary>
    public async Task<ImapClient> GetClientAsync(CancellationToken cancellationToken = default)
    {
        if (_client is { IsConnected: true, IsAuthenticated: true })
        {
            return _client;
        }
        Reset();
        _client = await _connect(cancellationToken);
        return _client;
    }

    /// <summary>今の接続を捨てる (次の GetClientAsync で接続し直す)</summary>
    public void Reset()
    {
        _client?.Dispose();
        _client = null;
    }

    /// <summary>LOGOUT して切断する。返事が無ければ、<see cref="DisconnectTimeout"/> で待つのをやめて捨てる</summary>
    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        if (_client is { IsConnected: true })
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(DisconnectTimeout);
            try
            {
                await _client.DisconnectAsync(quit: true, timeout.Token);
            }
            catch (Exception ex) when (ex is IOException or MailKit.ProtocolException or OperationCanceledException)
            {
                // 切断に失敗しても捨てるだけでよい
            }
        }
        Reset();
    }

    public void Dispose() => Reset();
}
