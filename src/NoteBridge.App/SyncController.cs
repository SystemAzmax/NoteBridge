using Microsoft.Extensions.Logging;
using NoteBridge.App.Resources;
using NoteBridge.App.Services;
using NoteBridge.Core;
using NoteBridge.Core.Sync;

namespace NoteBridge.App;

/// <summary>トレイアイコンに出す同期の状態</summary>
internal enum SyncStatus
{
    /// <summary>同期していない (設定が無い、初回の同期を取りやめた、など)</summary>
    Stopped,

    /// <summary>同期済み (次の保存か定期同期を待っている)</summary>
    Synced,

    Syncing,

    Error,

    Paused,
}

/// <summary>
/// 同期の開始・一時停止・再開・停止をまとめる。
/// StartAsync などは UI のスレッドから呼ぶ。イベントは同期のスレッドから来ることがある。
/// </summary>
internal sealed class SyncController(ILogger logger)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>組ごとの、最後の同期の結果 (組だけの同期のあとも、ほかの組のエラーなどを状態に残すため)</summary>
    private readonly Dictionary<SyncServiceFolder, FolderSyncState> _folderStates = [];
    private readonly Lock _folderStatesGate = new();
    private SyncSession? _session;
    private SyncService? _service;
    private CancellationTokenSource? _running;
    private Task _runTask = Task.CompletedTask;

    /// <summary>同期を始めている途中 (初回の同期の確認を含む) を取りやめるためのもの。始めている途中でなければ null</summary>
    private CancellationTokenSource? _starting;

    /// <summary>始める・止めるを求めた回数。待っている間に新しい求めが来たら、古い求めは何もしない</summary>
    private int _requests;

    /// <summary>状態が変わった (状態と、トレイに出す説明)</summary>
    public event Action<SyncStatus, string>? StatusChanged;

    /// <summary>組 1 つの同期が終わった (途中で打ち切ったときは、それまでにしたことがあれば知らせる)</summary>
    public event Action<SyncReport>? SyncCompleted;

    /// <summary>同期に失敗した (接続できないなど。少し待ってからもう一度試す)</summary>
    public event Action<Exception>? SyncFailed;

    public SyncStatus Status { get; private set; } = SyncStatus.Stopped;

    /// <summary>同期を続けている (一時停止中も含む)</summary>
    public bool IsRunning => _service is not null;

    /// <summary>初回の同期を取りやめた組があり、その組は同期していない (同期を始め直すと、もう一度確認する)</summary>
    public bool HasSkippedFirstSync { get; private set; }

    /// <summary>
    /// 設定を読み直して同期を始める (動いていれば止めてから、始めている途中なら取りやめてから、始め直す)。
    /// 初回の同期がまだの組は、ドライランの結果を <paramref name="confirmFirstSync"/> で見せて確認を取る (開発指示書 7 章)。
    /// 取りやめたら、その組を外して、ほかの組の同期を続ける。
    /// 答えを待つ間に <see cref="StopAsync"/> か、もう一度このメソッドを呼ぶと、渡したトークンを取り消す (確認画面を閉じて false を返す)。
    /// </summary>
    /// <exception cref="SyncSessionException">同期を始められない (設定が足りない、ほかの NoteBridge が同期している、など)</exception>
    public async Task StartAsync(Func<IReadOnlyList<FirstSyncPlan>, CancellationToken, Task<bool>> confirmFirstSync)
    {
        var request = ++_requests;
        _starting?.Cancel();
        await _gate.WaitAsync();
        try
        {
            if (request != _requests)
            {
                return;
            }
            using var starting = new CancellationTokenSource();
            _starting = starting;
            try
            {
                await StartCoreAsync(confirmFirstSync, starting.Token);
            }
            catch (OperationCanceledException) when (starting.IsCancellationRequested)
            {
                logger.LogInformation("同期を始めるのを取りやめました");
                SetStatus(SyncStatus.Stopped, Strings.StatusNotSyncing);
            }
            finally
            {
                _starting = null;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task StartCoreAsync(Func<IReadOnlyList<FirstSyncPlan>, CancellationToken, Task<bool>> confirmFirstSync, CancellationToken cancellationToken)
    {
        await StopCoreAsync();
        HasSkippedFirstSync = false;
        var settings = SettingsStore.Load(AppPaths.SettingsFile);
        SetStatus(SyncStatus.Syncing, Strings.StatusPreparing);
        SyncSession session;
        try
        {
            session = SyncSession.Open(settings, AppPaths.StateFolder, logger, AppPaths.LegacyStateDatabase);
        }
        catch
        {
            SetStatus(SyncStatus.Stopped, Strings.StatusNotSyncing);
            throw;
        }

        IReadOnlyList<SyncFolderSession> folders;
        try
        {
            var first = session.Folders.Where(f => f.IsFirstSync).ToList();
            var synced = first.Count > 0 && !settings.DryRun
                ? await RunFirstSyncAsync(session, first, confirmFirstSync, cancellationToken)
                : first;
            // 初回の同期を取りやめた組と、確かめられなかった組は外す
            folders = session.Folders.Where(f => !first.Contains(f) || synced.Contains(f)).ToList();
            HasSkippedFirstSync = folders.Count < session.Folders.Count;
        }
        catch (Exception ex)
        {
            await session.Provider.DisconnectAsync(CancellationToken.None);
            session.Dispose();
            if (ex is not OperationCanceledException)
            {
                SetStatus(SyncStatus.Error, string.Format(Strings.StatusCannotStart, ex.Message));
            }
            throw;
        }
        if (folders.Count == 0)
        {
            await session.Provider.DisconnectAsync(CancellationToken.None);
            session.Dispose();
            SetStatus(SyncStatus.Stopped, Strings.StatusFirstSyncCanceled);
            return;
        }

        _session = session;
        _service = session.CreateService(settings.DryRun, logger, folders);
        _service.SyncStarted += reason => SetStatus(SyncStatus.Syncing, string.Format(Strings.StatusSyncing, reason));
        _service.FolderSynced += OnFolderSynced;
        _service.FolderInterrupted += result => SyncCompleted?.Invoke(result.Report);
        _service.SyncCompleted += OnSyncCompleted;
        _service.SyncFailed += OnSyncFailed;
        Run();
    }

    /// <summary>
    /// 初回の同期がまだの組の、することを見せて確認を取り、同期する。同期を続ける組を返す (取りやめたら空)。
    /// 接続できないときと、同期できる組が 1 つも無いときは、待ってやり直す
    /// </summary>
    private async Task<IReadOnlyList<SyncFolderSession>> RunFirstSyncAsync(SyncSession session, IReadOnlyList<SyncFolderSession> first,
        Func<IReadOnlyList<FirstSyncPlan>, CancellationToken, Task<bool>> confirmFirstSync, CancellationToken cancellationToken)
    {
        var plans = await Task.Run(() => FirstSyncPlanner.PlanAsync(first, first.Count < session.Folders.Count, SyncServiceOptions.From(session.Settings, dryRun: false),
            session.Provider.Reset, logger, () => SetStatus(SyncStatus.Syncing, Strings.StatusCheckingFirstSync), OnSyncFailed, cancellationToken), cancellationToken);
        var ready = plans.Where(p => p.Failure is null).Select(p => p.Folder).ToList();
        // 調べ終わってから、ここに戻るまでの間に取りやめていたら、確認画面を開かない
        cancellationToken.ThrowIfCancellationRequested();
        if (ready.Count > 0)
        {
            SetStatus(SyncStatus.Syncing, Strings.StatusCheckingFirstSync);
            var confirmed = await confirmFirstSync(plans, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!confirmed)
            {
                logger.LogInformation("初回の同期を取りやめました: {Folders}", string.Join(", ", first.Select(f => f.Name)));
                return [];
            }
        }

        SetStatus(SyncStatus.Syncing, Strings.StatusFirstSyncRunning);
        foreach (var folder in ready)
        {
            var report = new SyncReport(dryRun: false);
            try
            {
                await Task.Run(() => folder.Engine.SyncOnceAsync(report, cancellationToken), cancellationToken);
                folder.MarkSynced();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 確認は済んだので、このあと同期を続けるもの (SyncService) に任せる (接続の失敗なら、待ってやり直す)
                logger.LogWarning(ex, "初回の同期の途中で失敗しました。同期を始めてからやり直します: {Folder}", folder.Name);
                break;
            }
            finally
            {
                // 途中で失敗しても、それまでにしたことは知らせる (次の同期では知らせないため)
                if (report.Actions.Count > 0)
                {
                    SyncCompleted?.Invoke(report);
                }
            }
        }
        return ready;
    }

    /// <summary>今すぐ同期する</summary>
    public void SyncNow() => _service?.RequestSync();

    /// <summary>同期を一時停止する (保存の検知も止める。同期のロックは持ったまま)</summary>
    public async Task PauseAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_service is null || Status == SyncStatus.Paused)
            {
                return;
            }
            await CancelRunAsync();
            SetStatus(SyncStatus.Paused, Strings.StatusPaused);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>一時停止をやめる (始めにフル照合する)</summary>
    public async Task ResumeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_service is null || Status != SyncStatus.Paused)
            {
                return;
            }
            Run();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>同期を止め、ロックと接続を手放す。始めている途中 (初回の同期の確認を含む) なら、取りやめる</summary>
    public async Task StopAsync()
    {
        _requests++;
        _starting?.Cancel();
        await _gate.WaitAsync();
        try
        {
            await StopCoreAsync();
            SetStatus(SyncStatus.Stopped, Strings.StatusNotSyncing);
        }
        finally
        {
            _gate.Release();
        }
    }

    private void Run()
    {
        var service = _service!;
        _running = new CancellationTokenSource();
        var token = _running.Token;
        _runTask = Task.Run(() => service.RunAsync(token));
        SetStatus(SyncStatus.Syncing, Strings.StatusStarting);
    }

    private async Task CancelRunAsync()
    {
        if (_running is null)
        {
            return;
        }
        await _running.CancelAsync();
        try
        {
            await _runTask;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "同期を止めるときに失敗しました");
        }
        _running.Dispose();
        _running = null;
    }

    private async Task StopCoreAsync()
    {
        await CancelRunAsync();
        _service = null;
        lock (_folderStatesGate)
        {
            _folderStates.Clear();
        }
        if (_session is not null)
        {
            await _session.Provider.DisconnectAsync(CancellationToken.None);
            _session.Dispose();
            _session = null;
        }
    }

    private void OnFolderSynced(SyncFolderResult result)
    {
        lock (_folderStatesGate)
        {
            _folderStates[result.Folder] = FolderSyncState.From(result);
        }
        SyncCompleted?.Invoke(result.Report);
    }

    private void OnSyncCompleted(string reason, IReadOnlyList<SyncFolderResult> results)
    {
        List<FolderSyncState> folders;
        lock (_folderStatesGate)
        {
            folders = [.. _folderStates.Values];
        }
        var (isError, message) = SyncStatusText.AfterSync(folders, $"{DateTime.Now:HH:mm}", results.Any(r => r.Report.DryRun), HasSkippedFirstSync);
        SetStatus(isError ? SyncStatus.Error : SyncStatus.Synced, message);
    }

    private void OnSyncFailed(Exception exception, TimeSpan wait)
    {
        SyncFailed?.Invoke(exception);
        var after = wait.TotalMinutes >= 1
            ? string.Format(Strings.WaitMinutes, $"{wait.TotalMinutes:0}")
            : string.Format(Strings.WaitSeconds, $"{wait.TotalSeconds:0}");
        SetStatus(SyncStatus.Error, string.Format(Strings.StatusRetrying, exception.Message, after));
    }

    private void SetStatus(SyncStatus status, string message)
    {
        // 一時停止中は、止める途中で来た知らせで状態を変えない
        if (Status == SyncStatus.Paused && status != SyncStatus.Paused && _running is null && _service is not null)
        {
            return;
        }
        Status = status;
        StatusChanged?.Invoke(status, message);
    }
}
