using MailKit;
using MailKit.Net.Imap;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using NoteBridge.Core.Resources;

namespace NoteBridge.Core.Notes;

/// <summary>メモのフォルダーの変化を知らせる。同期を続けるもの (SyncService) が、同期のきっかけにする</summary>
public interface IRemoteChangeWatcher
{
    /// <summary>フォルダーのメッセージが増えた・減った (同期とは別のスレッドから呼ばれる)</summary>
    event Action? Changed;

    /// <summary>止めるまで変化を待ち続ける (止めたときは例外を投げずに終わる)</summary>
    Task RunAsync(CancellationToken cancellationToken);
}

/// <summary>IMAP IDLE で待つときの設定</summary>
public sealed record ImapIdleWatcherOptions
{
    /// <summary>接続に失敗したときの待ち時間の最初の値と上限 (指数バックオフ。同期と同じ値)</summary>
    public TimeSpan InitialBackoff { get; init; } = TimeSpan.FromSeconds(5);

    public TimeSpan MaxBackoff { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// 最初の知らせのあと、続けて来る知らせをまとめるために待つ時間。
    /// iPhone は版を追加してから古い版のラベルを外す (EXISTS と EXPUNGE が続けて来る) ため
    /// </summary>
    public TimeSpan CoalesceDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// IDLE をかけ直す間隔。Gmail は IDLE 中の知らせを 30〜80 秒ほど遅らせるが、
    /// IDLE をかけ直すとその時点の変化を返すため、短い間隔でかけ直す (docs/note-format.md 10 章)
    /// </summary>
    public TimeSpan RefreshInterval { get; init; } = TimeSpan.FromSeconds(10);
}

/// <summary>
/// IMAP IDLE で、同期するフォルダーの変化 (iPhone が版を追加した・ラベルを外したなど) を待つ (開発指示書 6.2 の 4)。
/// IDLE の間はその接続でほかのコマンドを送れないため、同期とは別の接続を使う。フォルダーは読み取り専用で開く。
/// IDLE のかけ直し (<see cref="ImapIdleWatcherOptions.RefreshInterval"/> ごと) と、
/// IDLE に対応していないサーバーでの NOOP による確認は MailKit の ImapIdleSession が行う。
/// 接続が切れたら、指数バックオフで待ってから接続し直す。その間も定期同期で変更を拾える。
/// </summary>
public sealed class ImapIdleWatcher : IRemoteChangeWatcher
{
    private readonly Func<CancellationToken, Task<ImapClient>> _connect;
    private readonly string _folderName;
    private readonly ILogger _logger;
    private readonly ImapIdleWatcherOptions _options;

    /// <param name="connect">接続・認証済みのクライアントを新しく作る (このクラスが破棄する)</param>
    /// <param name="folderName">同期対象の IMAP フォルダー</param>
    public ImapIdleWatcher(Func<CancellationToken, Task<ImapClient>> connect, string folderName, ILogger logger, ImapIdleWatcherOptions? options = null)
    {
        _connect = connect ?? throw new ArgumentNullException(nameof(connect));
        ArgumentException.ThrowIfNullOrWhiteSpace(folderName);
        if (!ImapFolders.IsSyncable(folderName))
        {
            throw new ArgumentException(string.Format(Strings.ImapFolderNotAllowed, folderName), nameof(folderName));
        }
        _folderName = folderName;
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options ?? new ImapIdleWatcherOptions();
    }

    public event Action? Changed;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var failures = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await WatchAsync(reconnected: failures > 0, onConnected: () => failures = 0, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                failures++;
                var wait = ex is AuthenticationException ? _options.MaxBackoff : Backoff(failures);
                _logger.LogWarning(ex, "IMAP IDLE で待てませんでした。{Wait} 後に接続し直します (それまでは定期同期で変更を拾います)", wait);
                try
                {
                    await Task.Delay(wait, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    /// <summary>接続してフォルダーを開き、止めるか接続が切れるまで変化を待つ</summary>
    /// <param name="reconnected">接続し直した (切れている間の変化を拾うため、同期を求める)</param>
    private async Task WatchAsync(bool reconnected, Action onConnected, CancellationToken cancellationToken)
    {
        using var client = await _connect(cancellationToken);
        try
        {
            var folder = await client.GetFolderAsync(_folderName, cancellationToken);
            await folder.OpenAsync(FolderAccess.ReadOnly, cancellationToken);
            onConnected();
            _logger.LogInformation("IMAP IDLE で {Folder} の変化を待ちます", _folderName);
            if (reconnected)
            {
                Changed?.Invoke();
            }

            var session = client.CreateIdleSession(new ImapIdleOptions
            {
                CoalesceDelay = _options.CoalesceDelay,
                RefreshInterval = _options.RefreshInterval,
                PollInterval = _options.RefreshInterval,
            });
            while (true)
            {
                var changes = await session.WaitForChangesAsync(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                // メッセージが増えた・減ったときだけ知らせる (既読などのフラグの変化では同期しない)
                if (changes.Events.Any(e => e is CountChangedIdleEvent or MessageExpungedIdleEvent or MessagesVanishedIdleEvent))
                {
                    _logger.LogDebug("IMAP IDLE で {Folder} の変化を受け取りました", _folderName);
                    Changed?.Invoke();
                }
            }
        }
        finally
        {
            await DisconnectQuietlyAsync(client);
        }
    }

    /// <summary>LOGOUT して切断する。止めるときも呼ぶため、長くは待たない</summary>
    private static async Task DisconnectQuietlyAsync(ImapClient client)
    {
        if (!client.IsConnected)
        {
            return;
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await client.DisconnectAsync(quit: true, timeout.Token);
        }
        catch (Exception ex) when (ex is IOException or MailKit.ProtocolException or OperationCanceledException or InvalidOperationException)
        {
            // 切断に失敗しても捨てるだけでよい
        }
    }

    private TimeSpan Backoff(int failures)
    {
        var seconds = _options.InitialBackoff.TotalSeconds * Math.Pow(2, Math.Min(failures - 1, 16));
        return TimeSpan.FromSeconds(Math.Min(seconds, _options.MaxBackoff.TotalSeconds));
    }
}
