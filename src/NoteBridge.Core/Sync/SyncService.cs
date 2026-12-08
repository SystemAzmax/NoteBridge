using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using NoteBridge.Core.Conversion;
using NoteBridge.Core.Local;
using NoteBridge.Core.Notes;
using NoteBridge.Core.Resources;

namespace NoteBridge.Core.Sync;

/// <summary>同期を続けるときの設定</summary>
/// <param name="PollInterval">リモートを含むフル照合の間隔 (6.2 の定期同期)</param>
/// <param name="Debounce">保存イベントが止んでから同期するまでの待ち時間</param>
/// <param name="DryRun">何も書き込まない</param>
public sealed record SyncServiceOptions(TimeSpan PollInterval, TimeSpan Debounce, bool DryRun)
{
    /// <summary>使用中で読めなかったファイルがあったときに、同期をやり直すまでの間隔と回数</summary>
    public TimeSpan DeferredRetryInterval { get; init; } = TimeSpan.FromSeconds(5);

    public int MaxDeferredRetries { get; init; } = 3;

    /// <summary>接続に失敗したときの待ち時間の最初の値と上限 (指数バックオフ)</summary>
    public TimeSpan InitialBackoff { get; init; } = TimeSpan.FromSeconds(5);

    public TimeSpan MaxBackoff { get; init; } = TimeSpan.FromMinutes(5);

    public static SyncServiceOptions From(NoteBridgeSettings settings, bool dryRun) =>
        new(settings.PollInterval, TimeSpan.FromMilliseconds(Math.Max(0, settings.DebounceMilliseconds)), dryRun || settings.DryRun);
}

/// <summary>
/// 同期を続ける (CLI の watch とトレイアプリで使う)。開発指示書 6.2 と 7 章。
/// - フォルダーの保存検知 (デバウンス付き)、定期同期、手動の同期の求めを 1 つの待ち行列にまとめ、同期は 1 つずつ行う
/// - 自分が書いたファイルの監視イベントは、内容のハッシュが同じなら無視する (ループ防止)
/// - リモートの変化の知らせ (IMAP IDLE) は、保存の検知と同じ時間だけ止むのを待ってから同期を求める。
///   自分がメモを書いたときにも知らせが来て同期し直すが、変化が無いので何も書かない
/// - 使用中で読めなかったファイルがあれば、間隔をあけて数回やり直す
/// - 接続に失敗したら、指数バックオフで待ってから接続し直す
/// </summary>
public sealed class SyncService
{
    private readonly SyncEngine _engine;
    private readonly LocalFolderStore _local;
    private readonly SyncServiceOptions _options;
    private readonly Action _resetConnection;
    private readonly IRemoteChangeWatcher? _remoteWatcher;
    private readonly ILogger _logger;
    private readonly Channel<string> _triggers = Channel.CreateUnbounded<string>();
    private readonly Dictionary<string, OwnWrite> _ownWrites = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _ownWritesGate = new();

    /// <param name="resetConnection">接続を捨てる処理 (次の同期で接続し直す)</param>
    /// <param name="remoteWatcher">リモートの変化を知らせるもの (IMAP IDLE)。null なら定期同期だけでリモートの変化を拾う</param>
    public SyncService(SyncEngine engine, LocalFolderStore local, SyncServiceOptions options, Action resetConnection, ILogger logger,
        IRemoteChangeWatcher? remoteWatcher = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _local = local ?? throw new ArgumentNullException(nameof(local));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _resetConnection = resetConnection ?? throw new ArgumentNullException(nameof(resetConnection));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _remoteWatcher = remoteWatcher;
    }

    /// <summary>同期を始める (同期する理由)</summary>
    public event Action<string>? SyncStarted;

    /// <summary>同期が終わった (同期した理由と結果)</summary>
    public event Action<string, SyncReport>? SyncCompleted;

    /// <summary>同期に失敗した (次に試すまでの待ち時間)</summary>
    public event Action<Exception, TimeSpan>? SyncFailed;

    /// <summary>今すぐ同期することを求める (トレイの「今すぐ同期」など)。理由を省くと「手動」</summary>
    public void RequestSync(string? reason = null) => _triggers.Writer.TryWrite(reason ?? Strings.SyncReasonManual);

    /// <summary>止めるまで同期を続ける (止めたときは例外を投げずに終わる)</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var watcher = new FolderWatcher(_local.Root, _local.IsTargetName, _options.Debounce);
        watcher.FileSettled += name =>
        {
            if (IsOwnWrite(name))
            {
                _logger.LogDebug("同期で書いたファイルのイベントなので無視します: {Name}", name);
                return;
            }
            RequestSync(string.Format(Strings.SyncReasonSaved, name));
        };
        watcher.OverflowDetected += ex =>
        {
            _logger.LogWarning(ex, "フォルダー監視のイベントを取りこぼした可能性があります。フル照合します");
            RequestSync(Strings.SyncReasonWatcherOverflow);
        };
        watcher.Start();

        // リモートの変化の知らせは、止んでから保存の検知と同じ時間がたったら同期を求める (iPhone は入力中、数秒ごとに版を足す)
        using var remoteDebounce = new Timer(_ => RequestSync(Strings.SyncReasonRemoteChanged));
        var remoteDebounceGate = new Lock();
        var remoteStopped = false;
        void OnRemoteChanged()
        {
            lock (remoteDebounceGate)
            {
                if (!remoteStopped)
                {
                    remoteDebounce.Change(_options.Debounce, Timeout.InfiniteTimeSpan);
                }
            }
        }
        Task? remoteTask = null;
        if (_remoteWatcher is not null)
        {
            _remoteWatcher.Changed += OnRemoteChanged;
            remoteTask = Task.Run(() => _remoteWatcher.RunAsync(cancellationToken), CancellationToken.None);
        }

        try
        {
            RequestSync(Strings.SyncReasonStart);
            await RunLoopAsync(cancellationToken);
        }
        finally
        {
            if (_remoteWatcher is not null)
            {
                _remoteWatcher.Changed -= OnRemoteChanged;
                lock (remoteDebounceGate)
                {
                    remoteStopped = true;
                }
                await AwaitQuietlyAsync(remoteTask!);
            }
        }
    }

    /// <summary>リモートの変化を待つ処理の終わりを待つ (失敗していても、同期は止めずに終える)</summary>
    private async Task AwaitQuietlyAsync(Task task)
    {
        try
        {
            await task;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "リモートの変化を待つ処理が失敗していました");
        }
    }

    /// <summary>止めるまで、同期の求めを待っては同期する</summary>
    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        var failures = 0;
        var deferredRetries = 0;
        var wait = TimeSpan.Zero;
        while (!cancellationToken.IsCancellationRequested)
        {
            // 接続に失敗した後のバックオフ中は、保存の検知でも早めに試さない
            string reason;
            try
            {
                reason = await WaitForTriggerAsync(wait, listen: failures == 0, cancellationToken) ?? Strings.SyncReasonPeriodic;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            while (_triggers.Reader.TryRead(out _))
            {
                // 待っている間にたまった求めは、この 1 回の同期にまとめる
            }

            try
            {
                SyncStarted?.Invoke(reason);
                var report = await _engine.SyncOnceAsync(_options.DryRun, cancellationToken);
                failures = 0;
                RememberOwnWrites(report);
                SyncCompleted?.Invoke(reason, report);

                if (report.Actions.Any(a => a.Kind == SyncActionKind.Deferred) && deferredRetries < _options.MaxDeferredRetries)
                {
                    deferredRetries++;
                    wait = _options.DeferredRetryInterval;
                }
                else
                {
                    deferredRetries = 0;
                    wait = _options.PollInterval;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                failures++;
                _resetConnection();
                wait = ex is NoteStoreConnectionException { IsAuthenticationFailure: true }
                    ? _options.MaxBackoff
                    : Backoff(failures);
                _logger.LogError(ex, "同期に失敗しました。{Wait} 後にもう一度試します", wait);
                SyncFailed?.Invoke(ex, wait);
            }
        }
    }

    private TimeSpan Backoff(int failures)
    {
        var seconds = _options.InitialBackoff.TotalSeconds * Math.Pow(2, Math.Min(failures - 1, 16));
        return TimeSpan.FromSeconds(Math.Min(seconds, _options.MaxBackoff.TotalSeconds));
    }

    /// <summary>同期の求めを待つ。時間切れなら null (定期同期)</summary>
    private async Task<string?> WaitForTriggerAsync(TimeSpan timeout, bool listen, CancellationToken cancellationToken)
    {
        if (listen && _triggers.Reader.TryRead(out var ready))
        {
            return ready;
        }
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timer.CancelAfter(timeout);
        try
        {
            if (!listen)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, timer.Token);
            }
            while (await _triggers.Reader.WaitToReadAsync(timer.Token))
            {
                if (_triggers.Reader.TryRead(out var reason))
                {
                    return reason;
                }
            }
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>同期で書いた・移したファイルを覚えておく (直後の監視イベントを無視するため)</summary>
    private void RememberOwnWrites(SyncReport report)
    {
        if (report.DryRun)
        {
            return;
        }
        var expires = DateTimeOffset.UtcNow + _options.Debounce + TimeSpan.FromSeconds(30);
        lock (_ownWritesGate)
        {
            foreach (var key in _ownWrites.Where(kv => kv.Value.Expires < DateTimeOffset.UtcNow).Select(kv => kv.Key).ToList())
            {
                _ownWrites.Remove(key);
            }
            foreach (var action in report.Actions)
            {
                switch (action.Kind)
                {
                    case SyncActionKind.UpdatedLocal or SyncActionKind.CreatedLocal or SyncActionKind.CreatedRemote or SyncActionKind.Linked:
                        Remember(action.RelativePath, expires);
                        break;
                    case SyncActionKind.Conflict:
                        Remember(action.Detail, expires);
                        break;
                    case SyncActionKind.DeletedLocal when action.RelativePath is not null:
                        _ownWrites[action.RelativePath] = new OwnWrite(null, expires);
                        break;
                }
            }
        }
    }

    private void Remember(string? path, DateTimeOffset expires)
    {
        if (path is null)
        {
            return;
        }
        try
        {
            var file = _local.Read(path);
            _ownWrites[path] = new OwnWrite(file is null ? null : TextNormalizer.Hash(file.Text), expires);
        }
        catch (IOException)
        {
            // 読めなければ覚えない (イベントが来たら同期する)
        }
    }

    private bool IsOwnWrite(string name)
    {
        OwnWrite own;
        lock (_ownWritesGate)
        {
            if (!_ownWrites.TryGetValue(name, out own!) || own.Expires < DateTimeOffset.UtcNow)
            {
                return false;
            }
        }
        try
        {
            var file = _local.Read(name);
            return own.Hash is null ? file is null : file is not null && TextNormalizer.Hash(file.Text) == own.Hash;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <param name="Hash">書いた内容のハッシュ。null はファイルを移した (無いはず)</param>
    private sealed record OwnWrite(string? Hash, DateTimeOffset Expires);
}
