using System.Diagnostics;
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

    /// <summary>
    /// フォルダーの監視が、始めてからこれより早くエラーで止まったら、すぐには同期しない (作り直しては止まるのを、待たずに繰り返さないため)。
    /// 定期同期の間隔のほうが短ければ、その間隔にする。
    /// 見つからなかったフォルダーが見えるようになったかも、この間隔で調べる
    /// </summary>
    public TimeSpan WatcherRestartInterval { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>同期に失敗したあと、もう一度試すまでの待ち時間 (認証の失敗は、すぐに試しても直らないので上限まで待つ)</summary>
    /// <param name="failures">続けて失敗した回数 (1 から)</param>
    public TimeSpan WaitAfter(Exception exception, int failures)
    {
        if (exception is NoteStoreConnectionException { IsAuthenticationFailure: true })
        {
            return MaxBackoff;
        }
        var seconds = InitialBackoff.TotalSeconds * Math.Pow(2, Math.Min(failures - 1, 16));
        return TimeSpan.FromSeconds(Math.Min(seconds, MaxBackoff.TotalSeconds));
    }

    public static SyncServiceOptions From(NoteBridgeSettings settings, bool dryRun) =>
        new(settings.PollInterval, TimeSpan.FromMilliseconds(Math.Max(0, settings.DebounceMilliseconds)), dryRun || settings.DryRun);
}

/// <summary>同期を続けるフォルダーの組 1 つ</summary>
/// <param name="name">ログと画面に出す名前</param>
/// <param name="remoteWatcher">リモートの変化を知らせるもの (IMAP IDLE)。null なら定期同期だけでリモートの変化を拾う</param>
public sealed class SyncServiceFolder(string name, SyncEngine engine, LocalFolderStore local, IRemoteChangeWatcher? remoteWatcher = null)
{
    public string Name { get; } = name ?? throw new ArgumentNullException(nameof(name));

    public SyncEngine Engine { get; } = engine ?? throw new ArgumentNullException(nameof(engine));

    public LocalFolderStore Local { get; } = local ?? throw new ArgumentNullException(nameof(local));

    public IRemoteChangeWatcher? RemoteWatcher { get; } = remoteWatcher;
}

/// <summary>組 1 つの同期の結果</summary>
/// <param name="Failure">
/// 組の同期を最後までできなかった理由。フォルダーが見つからないなど、組だけの失敗は、<see cref="Report"/> にもエラーとして入れる。
/// 接続の失敗と停止で打ち切ったとき (<see cref="SyncService.FolderInterrupted"/>) は入れない (接続の失敗は <see cref="SyncService.SyncFailed"/> で知らせる)
/// </param>
public sealed record SyncFolderResult(SyncServiceFolder Folder, SyncReport Report, Exception? Failure = null);

/// <summary>
/// 同期を続ける (CLI の watch とトレイアプリで使う)。開発指示書 6.2 と 7 章。
/// - 組ごとのフォルダーの保存検知 (デバウンス付き)、定期同期、手動の同期の求めを 1 つの待ち行列にまとめ、同期は 1 つずつ行う。
///   組はすべて同じ IMAP の接続で同期する
/// - 保存やリモートの変化を検知したら、その組だけを同期する。定期同期と手動の同期は、すべての組を同期する
/// - 自分が書いたファイルの監視イベントは、内容のハッシュが同じなら無視する (ループ防止)
/// - リモートの変化の知らせ (IMAP IDLE) は、保存の検知と同じ時間だけ止むのを待ってから同期を求める。
///   自分がメモを書いたときにも知らせが来て同期し直すが、変化が無いので何も書かない
/// - 使用中で読めなかったファイルがあれば、間隔をあけて数回やり直す
/// - 接続に失敗したら、指数バックオフで待ってから接続し直す。組のフォルダーが見つからないなど、組だけの失敗では、ほかの組の同期を止めない
/// </summary>
public sealed class SyncService
{
    private readonly IReadOnlyList<FolderRuntime> _folders;
    private readonly SyncServiceOptions _options;
    private readonly TimeSpan _watcherRestartInterval;
    private readonly Action _resetConnection;
    private readonly ILogger _logger;
    private readonly Channel<Trigger> _triggers = Channel.CreateUnbounded<Trigger>();

    /// <param name="resetConnection">接続を捨てる処理 (次の同期で接続し直す)</param>
    public SyncService(IReadOnlyList<SyncServiceFolder> folders, SyncServiceOptions options, Action resetConnection, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(folders);
        if (folders.Count == 0)
        {
            throw new ArgumentException("同期するフォルダーがありません。", nameof(folders));
        }
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _watcherRestartInterval = Min(options.PollInterval, options.WatcherRestartInterval);
        _folders = folders.Select(f => new FolderRuntime(f, options.Debounce)).ToList();
        _resetConnection = resetConnection ?? throw new ArgumentNullException(nameof(resetConnection));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>同期を始める (同期する理由)</summary>
    public event Action<string>? SyncStarted;

    /// <summary>組 1 つの同期が終わった</summary>
    public event Action<SyncFolderResult>? FolderSynced;

    /// <summary>
    /// 接続の失敗や停止で、組 1 つの同期を途中で打ち切った。それまでにしたことがあるときだけ、<see cref="SyncFailed"/> より先に知らせる
    /// (競合などは、次の同期では知らせないため)
    /// </summary>
    public event Action<SyncFolderResult>? FolderInterrupted;

    /// <summary>同期が終わった (同期した理由と、同期した組の結果)</summary>
    public event Action<string, IReadOnlyList<SyncFolderResult>>? SyncCompleted;

    /// <summary>同期に失敗した (次に試すまでの待ち時間)</summary>
    public event Action<Exception, TimeSpan>? SyncFailed;

    /// <summary>すべての組を今すぐ同期することを求める (トレイの「今すぐ同期」など)。理由を省くと「手動」</summary>
    public void RequestSync(string? reason = null) => _triggers.Writer.TryWrite(new Trigger(reason ?? Strings.SyncReasonManual, null));

    private void RequestSync(string reason, FolderRuntime folder) => _triggers.Writer.TryWrite(new Trigger(reason, folder));

    /// <summary>止めるまで同期を続ける (止めたときは例外を投げずに終わる)</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var remoteTasks = new List<Task>();
        try
        {
            foreach (var folder in _folders)
            {
                StartFolderWatcher(folder);
                if (folder.Folder.RemoteWatcher is { } remoteWatcher)
                {
                    StartRemoteWatcher(folder, remoteWatcher);
                    remoteTasks.Add(Task.Run(() => remoteWatcher.RunAsync(cancellationToken), CancellationToken.None));
                }
            }

            RequestSync(Strings.SyncReasonStart);
            await RunLoopAsync(cancellationToken);
        }
        finally
        {
            foreach (var folder in _folders)
            {
                folder.Stop();
            }
            foreach (var task in remoteTasks)
            {
                await AwaitQuietlyAsync(task);
            }
        }
    }

    /// <summary>組のフォルダーの保存を検知し始める。フォルダーが無いなどで監視できなければ、定期同期だけで拾う</summary>
    private void StartFolderWatcher(FolderRuntime folder)
    {
        FolderWatcher watcher;
        try
        {
            watcher = new FolderWatcher(folder.Folder.Local.Root, folder.Folder.Local.IsTargetName, _options.Debounce);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            LogWatchFailure(folder, ex);
            return;
        }
        watcher.FileSettled += name =>
        {
            if (folder.IsOwnWrite(name))
            {
                _logger.LogDebug("同期で書いたファイルのイベントなので無視します: {Name}", name);
                return;
            }
            RequestSync(string.Format(Strings.SyncReasonSaved, name), folder);
        };
        var started = Stopwatch.GetTimestamp();
        watcher.OverflowDetected += ex =>
        {
            if (ex is InternalBufferOverflowException)
            {
                _logger.LogWarning(ex, "フォルダー監視のイベントを取りこぼした可能性があります。フル照合します: {Folder}", folder.Folder.Name);
                RequestSync(Strings.SyncReasonWatcherOverflow, folder);
                return;
            }
            // あふれのほかのエラー (ネットワークの切断など) では、監視そのものが止まる。次の同期の前に作り直す
            folder.WatcherStopped = true;
            if (Stopwatch.GetElapsedTime(started) < _watcherRestartInterval)
            {
                // 始めてすぐに止まった (変更の通知に対応していない場所など)。
                // ここで同期を求めると、作り直しては止まるのを待たずに繰り返すので、次の定期同期などに任せる
                LogWatchFailure(folder, ex);
                return;
            }
            _logger.LogWarning(ex, "フォルダーの監視が止まりました。フル照合して、監視を始め直します: {Folder}", folder.Folder.Name);
            RequestSync(Strings.SyncReasonWatcherStopped, folder);
        };
        folder.WatcherStopped = false;
        folder.WatcherStartedAt = started;
        try
        {
            watcher.Start();
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            watcher.Dispose();
            LogWatchFailure(folder, ex);
            return;
        }
        folder.Watcher = watcher;
    }

    /// <summary>
    /// 見つからなかったフォルダーが見えるようになったら、定期同期を待たずに、その組の同期を求める。
    /// 見えるようになるまでは、ここからは同期を求めない (Gmail への問い合わせとエラーのログを増やさないため)。定期同期の間隔のほうが短ければ、定期同期に任せる
    /// </summary>
    private void WaitForFolder(FolderRuntime folder)
    {
        if (_options.PollInterval <= _options.WatcherRestartInterval)
        {
            return;
        }
        var cancellationToken = folder.StartWaiting();
        // つながっていないネットワーク ドライブを調べると時間がかかることがあるので、ほかの組の同期を止めないように別に行う
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(_options.WatcherRestartInterval);
            try
            {
                while (await timer.WaitForNextTickAsync(cancellationToken))
                {
                    if (folder.Folder.Local.RootExists && !cancellationToken.IsCancellationRequested)
                    {
                        RequestSync(Strings.SyncReasonFolderFound, folder);
                        return;
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);
    }

    /// <summary>監視できないことを、続けて失敗している間は 1 回だけログに残す (同期のたびにやり直すため)</summary>
    private void LogWatchFailure(FolderRuntime folder, Exception exception)
    {
        if (!folder.WatchFailureLogged)
        {
            _logger.LogWarning(exception, "フォルダーの保存を検知できません。定期同期で同期します: {Folder}", folder.Folder.Name);
            folder.WatchFailureLogged = true;
        }
    }

    /// <summary>リモートの変化の知らせは、止んでから保存の検知と同じ時間がたったら同期を求める (iPhone は入力中、数秒ごとに版を足す)</summary>
    private void StartRemoteWatcher(FolderRuntime folder, IRemoteChangeWatcher remoteWatcher)
    {
        var debounce = new Timer(_ => RequestSync(Strings.SyncReasonRemoteChanged, folder));
        var gate = new Lock();
        var stopped = false;
        void OnRemoteChanged()
        {
            lock (gate)
            {
                if (!stopped)
                {
                    debounce.Change(_options.Debounce, Timeout.InfiniteTimeSpan);
                }
            }
        }
        remoteWatcher.Changed += OnRemoteChanged;
        folder.StopRemote = () =>
        {
            remoteWatcher.Changed -= OnRemoteChanged;
            lock (gate)
            {
                stopped = true;
            }
            debounce.Dispose();
        };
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
        var synced = false;
        var deferredRetries = 0;
        var deferred = new HashSet<FolderRuntime>();
        // 次にすべての組を同期する時刻。組だけの同期 (保存の検知など) では延ばさない
        var nextFullSync = Stopwatch.GetTimestamp();
        var wait = TimeSpan.Zero;
        while (!cancellationToken.IsCancellationRequested)
        {
            // 接続に失敗した後のバックオフ中は、保存の検知でも早めに試さない
            Trigger? trigger;
            try
            {
                trigger = await WaitForTriggerAsync(wait, listen: failures == 0, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            // 待っている間にたまった求めは、この 1 回の同期にまとめる。
            // 時間切れは、定期同期の時刻ならすべての組、そうでなければ読めなかったファイルのある組をやり直す
            var all = failures > 0 || (trigger is null ? deferred.Count == 0 || IsDue(nextFullSync) : trigger.Folder is null);
            var targets = new HashSet<FolderRuntime>();
            if (trigger is null)
            {
                targets.UnionWith(deferred);
            }
            else if (trigger.Folder is not null)
            {
                targets.Add(trigger.Folder);
            }
            while (_triggers.Reader.TryRead(out var more))
            {
                if (more.Folder is null)
                {
                    all = true;
                }
                else
                {
                    targets.Add(more.Folder);
                }
            }
            var reason = trigger?.Reason ?? Strings.SyncReasonPeriodic;
            var round = all ? _folders : _folders.Where(targets.Contains).ToList();

            try
            {
                SyncStarted?.Invoke(reason);
                var results = new List<SyncFolderResult>(round.Count);
                foreach (var folder in round)
                {
                    var result = await SyncFolderAsync(folder, cancellationToken);
                    results.Add(result);
                    if (result.Report.Actions.Any(a => a.Kind == SyncActionKind.Deferred))
                    {
                        deferred.Add(folder);
                    }
                    else
                    {
                        deferred.Remove(folder);
                    }
                    FolderSynced?.Invoke(result);
                }
                // 何も変えない同期はログに出さないので、始めてからと、失敗から戻ったときの最初の同期だけは残す
                if (!synced || failures > 0)
                {
                    _logger.LogInformation("同期しました ({Reason}): {Folders}", reason, string.Join(", ", round.Select(f => f.Folder.Name)));
                    synced = true;
                }
                failures = 0;
                if (all)
                {
                    nextFullSync = Stopwatch.GetTimestamp() + (long)(_options.PollInterval.TotalSeconds * Stopwatch.Frequency);
                }
                SyncCompleted?.Invoke(reason, results);

                if (deferred.Count > 0 && deferredRetries < _options.MaxDeferredRetries)
                {
                    deferredRetries++;
                    wait = Min(_options.DeferredRetryInterval, Until(nextFullSync));
                }
                else
                {
                    // やり直しの回数を使い切ったら、次の定期同期に任せる
                    deferredRetries = 0;
                    deferred.Clear();
                    wait = Until(nextFullSync);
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
                wait = _options.WaitAfter(ex, failures);
                _logger.LogError(ex, "同期に失敗しました。{Wait} 後にもう一度試します", wait);
                SyncFailed?.Invoke(ex, wait);
            }
        }
    }

    /// <summary>
    /// 組 1 つを同期する。接続の失敗は投げ直して、すべての組の同期を止める (同じ接続を使うため)。
    /// それ以外の失敗 (フォルダーが見つからないなど) は、その組のエラーとして、それまでにしたことと一緒に結果に入れる
    /// </summary>
    private async Task<SyncFolderResult> SyncFolderAsync(FolderRuntime folder, CancellationToken cancellationToken)
    {
        folder.StopWaiting();
        var report = new SyncReport(_options.DryRun);
        try
        {
            if (folder.Watcher is null || folder.WatcherStopped)
            {
                // 始めたときに無かったフォルダー (つながっていなかったネットワーク ドライブなど) が見えるようになったか、監視が止まった。
                // 同期の途中の保存を取りこぼさないよう、同期の前に始める
                folder.StopWatcher();
                StartFolderWatcher(folder);
            }
            else if (Stopwatch.GetElapsedTime(folder.WatcherStartedAt) >= _watcherRestartInterval)
            {
                // 監視が続いている。次に監視できなくなったら、またログに残す
                folder.WatchFailureLogged = false;
            }
            await folder.Folder.Engine.SyncOnceAsync(report, cancellationToken);
            folder.RememberSyncedFiles(report);
            return new SyncFolderResult(folder.Folder, report);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or NoteStoreConnectionException))
        {
            _logger.LogError(ex, "同期に失敗しました: {Folder}", folder.Folder.Name);
            if (ex is DirectoryNotFoundException || !folder.Folder.Local.RootExists)
            {
                // 無くなったフォルダーの監視は、戻ってきても動かない。次に同期できたときに作り直す
                folder.StopWatcher();
                WaitForFolder(folder);
            }
            report.Actions.Add(new SyncAction(SyncActionKind.Error, null, null, null, ex.Message));
            return new SyncFolderResult(folder.Folder, report, ex);
        }
        catch (Exception ex) when (report.Actions.Count > 0)
        {
            FolderInterrupted?.Invoke(new SyncFolderResult(folder.Folder, report, ex));
            throw;
        }
    }

    private static bool IsDue(long timestamp) => Stopwatch.GetTimestamp() >= timestamp;

    private static TimeSpan Until(long timestamp)
    {
        var remaining = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), timestamp);
        return remaining < TimeSpan.Zero ? TimeSpan.Zero : remaining;
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    /// <summary>同期の求めを待つ。時間切れなら null (定期同期か、やり直し)</summary>
    private async Task<Trigger?> WaitForTriggerAsync(TimeSpan timeout, bool listen, CancellationToken cancellationToken)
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
                if (_triggers.Reader.TryRead(out var trigger))
                {
                    return trigger;
                }
            }
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>同期の求め</summary>
    /// <param name="Folder">同期する組。null ならすべての組</param>
    private sealed record Trigger(string Reason, FolderRuntime? Folder);

    /// <summary>組 1 つの、同期を続けている間の状態 (保存の検知、自分が書いたファイル)</summary>
    private sealed class FolderRuntime
    {
        private readonly Dictionary<string, OwnWrite> _ownWrites = new(StringComparer.OrdinalIgnoreCase);
        private readonly Lock _ownWritesGate = new();

        /// <summary>自分の書き込みを覚えておく時間 (監視のイベントは、最後の書き込みから待ち時間のあとに来る)</summary>
        private readonly TimeSpan _ownWriteLifetime;

        private volatile bool _watcherStopped;

        /// <summary>見つからなかったフォルダーが見えるようになるのを待っている (待っていなければ null)</summary>
        private CancellationTokenSource? _waiting;

        public FolderRuntime(SyncServiceFolder folder, TimeSpan debounce)
        {
            Folder = folder;
            _ownWriteLifetime = debounce + TimeSpan.FromSeconds(30);
            // 書くたびに覚える (時間のかかる同期では、同期が終わる前にイベントが来るため)
            folder.Local.Writing += RememberOwnWrite;
        }

        public SyncServiceFolder Folder { get; }

        public FolderWatcher? Watcher { get; set; }

        /// <summary>監視を始めた時刻 (<see cref="Stopwatch.GetTimestamp"/>)</summary>
        public long WatcherStartedAt { get; set; }

        /// <summary>監視がエラーで止まった (監視のスレッドが書く)</summary>
        public bool WatcherStopped
        {
            get => _watcherStopped;
            set => _watcherStopped = value;
        }

        /// <summary>監視できないことを、もうログに残した</summary>
        public bool WatchFailureLogged { get; set; }

        /// <summary>リモートの変化の知らせを聞くのをやめる</summary>
        public Action? StopRemote { get; set; }

        public void StopWatcher()
        {
            Watcher?.Dispose();
            Watcher = null;
        }

        /// <summary>フォルダーが見えるようになるのを待ち始める (<see cref="StopWaiting"/> で取り消す)</summary>
        public CancellationToken StartWaiting()
        {
            StopWaiting();
            _waiting = new CancellationTokenSource();
            return _waiting.Token;
        }

        public void StopWaiting()
        {
            _waiting?.Cancel();
            _waiting?.Dispose();
            _waiting = null;
        }

        public void Stop()
        {
            StopWatcher();
            StopWaiting();
            StopRemote?.Invoke();
            StopRemote = null;
        }

        /// <summary>同期で書く・移すファイルを覚えておく (直後の監視イベントを無視するため)</summary>
        private void RememberOwnWrite(string path, string? hash)
        {
            var now = DateTimeOffset.UtcNow;
            lock (_ownWritesGate)
            {
                foreach (var key in _ownWrites.Where(kv => kv.Value.Expires < now).Select(kv => kv.Key).ToList())
                {
                    _ownWrites.Remove(key);
                }
                _ownWrites[path] = new OwnWrite(hash, now + _ownWriteLifetime);
            }
        }

        /// <summary>メモを作った・対応付けたファイルも覚えておく (その保存のイベントが続けて来ても、同期し直さないため)</summary>
        public void RememberSyncedFiles(SyncReport report)
        {
            if (report.DryRun)
            {
                return;
            }
            foreach (var (path, hash) in report.LinkedHashes)
            {
                RememberOwnWrite(path, hash);
            }
        }

        public bool IsOwnWrite(string name)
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
                var file = Folder.Local.Read(name);
                return own.Hash is null ? file is null : file is not null && TextNormalizer.Hash(file.Text) == own.Hash;
            }
            catch (Exception ex) when (IsReadFailure(ex))
            {
                return false;
            }
        }

        /// <summary>使用中、読む権限が無い、正規化できない文字があるなど (<see cref="SyncEngine"/> が、そのファイルだけの保留かエラーにする)</summary>
        private static bool IsReadFailure(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException;

        /// <param name="Hash">書いた内容のハッシュ。null はファイルを移した (無いはず)</param>
        private sealed record OwnWrite(string? Hash, DateTimeOffset Expires);
    }
}
