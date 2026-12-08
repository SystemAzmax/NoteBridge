using MailKit.Net.Imap;

namespace NoteBridge.Core.Notes;

/// <summary>
/// IMAP の接続を持ち、切れていれば接続し直す (開発指示書 7 章の耐障害性)。
/// アプリパスワードは接続するたびに受け取り、保持しない。
/// </summary>
public sealed class ImapClientProvider : IDisposable
{
    private readonly ImapSettings _imap;
    private readonly Func<string> _passwordProvider;
    private ImapClient? _client;

    /// <param name="passwordProvider">アプリパスワードを返す (資格情報マネージャーから読むなど)</param>
    public ImapClientProvider(ImapSettings imap, Func<string> passwordProvider)
    {
        _imap = imap ?? throw new ArgumentNullException(nameof(imap));
        _passwordProvider = passwordProvider ?? throw new ArgumentNullException(nameof(passwordProvider));
    }

    /// <summary>接続・認証済みのクライアントを返す。切れていれば接続し直す</summary>
    public async Task<ImapClient> GetClientAsync(CancellationToken cancellationToken = default)
    {
        if (_client is { IsConnected: true, IsAuthenticated: true })
        {
            return _client;
        }
        Reset();
        _client = await ImapConnection.ConnectAsync(_imap, _passwordProvider(), cancellationToken);
        return _client;
    }

    /// <summary>今の接続を捨てる (次の GetClientAsync で接続し直す)</summary>
    public void Reset()
    {
        _client?.Dispose();
        _client = null;
    }

    /// <summary>LOGOUT して切断する</summary>
    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        if (_client is { IsConnected: true })
        {
            try
            {
                await _client.DisconnectAsync(quit: true, cancellationToken);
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
