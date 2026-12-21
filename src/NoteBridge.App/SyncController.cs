using Microsoft.Extensions.Logging;
using NoteBridge.App.Resources;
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

/// <summary>初回の同期で、組 1 つがすること (ドライランの結果)</summary>
/// <param name="FolderName">組の名前 (ローカルのフォルダー ⇔ メモのフォルダー)</param>
internal sealed record FirstSyncPlan(string FolderName, SyncReport Plan);

/// <summary>
/// 同期の開始・一時停止・再開・停止をまとめる。
/// StartAsync などは UI のスレッドから呼ぶ。イベントは同期のスレッドから来ることがある。
/// </summary>
internal sealed class SyncController(ILogger logger)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>組ごとの、最後の同期でエラーがあったか (組だけの同期のあとも、ほかの組のエラーを状態に残すため)</summary>
    private readonly Dictionary<SyncServiceFolder, bool> _folderErrors = [];
    private readonly Lock _folderErrorsGate = new();
    private SyncSession? _session;
    private SyncService? _service;
    private CancellationTokenSource? _running;
    private Task _runTask = Task.CompletedTask;

    /// <summary>状態が変わった (状態と、トレイに出す説明)</summary>
    public event Action<SyncStatus, string>? StatusChanged;

    /// <summary>組 1 つの同期が終わった</summary>
    public event Action<SyncReport>? SyncCompleted;

    /// <summary>同期に失敗した (接続できないなど。少し待ってからもう一度試す)</summary>
    public event Action<Exception>? SyncFailed;

    public SyncStatus Status { get; private set; } = SyncStatus.Stopped;

    /// <summary>同期を続けている (一時停止中も含む)</summary>
    public bool IsRunning => _service is not null;

    /// <summary>初回の同期を取りやめた組があり、その組は同期していない (同期を始め直すと、もう一度確認する)</summary>
    public bool HasSkippedFirstSync { get; private set; }

    /// <summary>
    /// 初回の同期を確かめている (ドライランの最中と、確認画面の答えを待っている間)。
    /// この間は <see cref="StopAsync"/> が答えを待ち続けるため、アプリの再起動などは断る
    /// </summary>
    public bool IsConfirmingFirstSync { get; private set; }

    /// <summary>
    /// 設定を読み直して同期を始める (動いていれば止めてから始め直す)。
    /// 初回の同期がまだの組は、ドライランの結果を <paramref name="confirmFirstSync"/> で見せて確認を取る (開発指示書 7 章)。
    /// 取りやめたら、その組を外して、ほかの組の同期を続ける。
    /// </summary>
    /// <exception cref="SyncSessionException">同期を始められない (設定が足りない、ほかの NoteBridge が同期している、など)</exception>
    public async Task StartAsync(Func<IReadOnlyList<FirstSyncPlan>, Task<bool>> confirmFirstSync)
    {
        await _gate.WaitAsync();
        try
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

            var folders = session.Folders.ToList();
            try
            {
                var first = session.Folders.Where(f => f.IsFirstSync).ToList();
                if (first.Count > 0 && !settings.DryRun)
                {
                    SetStatus(SyncStatus.Syncing, Strings.StatusCheckingFirstSync);
                    bool confirmed;
                    // ドライランを始める前から立てる (ドライランの最中に止めようとしても、そのあと確認画面の答えを待つため)
                    IsConfirmingFirstSync = true;
                    try
                    {
                        var plans = new List<FirstSyncPlan>();
                        foreach (var folder in first)
                        {
                            plans.Add(new FirstSyncPlan(folder.Name, await Task.Run(() => folder.Engine.SyncOnceAsync(dryRun: true))));
                        }
                        confirmed = await confirmFirstSync(plans);
                    }
                    finally
                    {
                        IsConfirmingFirstSync = false;
                    }
                    if (confirmed)
                    {
                        SetStatus(SyncStatus.Syncing, Strings.StatusFirstSyncRunning);
                        foreach (var folder in first)
                        {
                            var report = await Task.Run(() => folder.Engine.SyncOnceAsync(dryRun: false));
                            folder.MarkSynced();
                            SyncCompleted?.Invoke(report);
                        }
                    }
                    else
                    {
                        folders.RemoveAll(first.Contains);
                        logger.LogInformation("初回の同期を取りやめました: {Folders}", string.Join(", ", first.Select(f => f.Name)));
                        if (folders.Count == 0)
                        {
                            session.Dispose();
                            SetStatus(SyncStatus.Stopped, Strings.StatusFirstSyncCanceled);
                            return;
                        }
                        HasSkippedFirstSync = true;
                    }
                }
            }
            catch
            {
                await session.Provider.DisconnectAsync(CancellationToken.None);
                session.Dispose();
                SetStatus(SyncStatus.Error, Strings.StatusFirstSyncFailed);
                throw;
            }

            _session = session;
            _service = session.CreateService(settings.DryRun, logger, folders);
            _service.SyncStarted += reason => SetStatus(SyncStatus.Syncing, string.Format(Strings.StatusSyncing, reason));
            _service.FolderSynced += OnFolderSynced;
            _service.SyncCompleted += OnSyncCompleted;
            _service.SyncFailed += OnSyncFailed;
            Run();
        }
        finally
        {
            _gate.Release();
        }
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

    /// <summary>同期を止め、ロックと接続を手放す</summary>
    public async Task StopAsync()
    {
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
        lock (_folderErrorsGate)
        {
            _folderErrors.Clear();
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
        lock (_folderErrorsGate)
        {
            _folderErrors[result.Folder] = result.Report.HasErrors;
        }
        SyncCompleted?.Invoke(result.Report);
    }

    private void OnSyncCompleted(string reason, IReadOnlyList<SyncFolderResult> results)
    {
        bool hasErrors;
        lock (_folderErrorsGate)
        {
            hasErrors = _folderErrors.Values.Any(e => e);
        }
        var time = $"{DateTime.Now:HH:mm}";
        if (hasErrors)
        {
            SetStatus(SyncStatus.Error, string.Format(Strings.StatusPartialFailure, time));
        }
        else if (results.Any(r => r.Report.DryRun))
        {
            SetStatus(SyncStatus.Synced, string.Format(Strings.StatusSyncedDryRun, time));
        }
        else
        {
            SetStatus(SyncStatus.Synced, string.Format(HasSkippedFirstSync ? Strings.StatusSyncedFirstSyncSkipped : Strings.StatusSynced, time));
        }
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
