using Microsoft.Extensions.Logging;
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
    private SyncSession? _session;
    private SyncService? _service;
    private CancellationTokenSource? _running;
    private Task _runTask = Task.CompletedTask;

    /// <summary>状態が変わった (状態と、トレイに出す説明)</summary>
    public event Action<SyncStatus, string>? StatusChanged;

    /// <summary>同期が終わった</summary>
    public event Action<SyncReport>? SyncCompleted;

    /// <summary>同期に失敗した (接続できないなど。少し待ってからもう一度試す)</summary>
    public event Action<Exception>? SyncFailed;

    public SyncStatus Status { get; private set; } = SyncStatus.Stopped;

    /// <summary>同期を続けている (一時停止中も含む)</summary>
    public bool IsRunning => _service is not null;

    /// <summary>
    /// 設定を読み直して同期を始める (動いていれば止めてから始め直す)。
    /// 初回は、ドライランの結果を <paramref name="confirmFirstSync"/> で見せて確認を取る (開発指示書 7 章)。
    /// </summary>
    /// <exception cref="SyncSessionException">同期を始められない (設定が足りない、ほかの NoteBridge が同期している、など)</exception>
    public async Task StartAsync(bool resetIfTargetChanged, Func<SyncReport, Task<bool>> confirmFirstSync)
    {
        await _gate.WaitAsync();
        try
        {
            await StopCoreAsync();
            var settings = SettingsStore.Load(AppPaths.SettingsFile);
            SetStatus(SyncStatus.Syncing, "同期の準備をしています");
            SyncSession session;
            try
            {
                session = SyncSession.Open(settings, AppPaths.StateDatabase, logger, resetIfTargetChanged);
            }
            catch
            {
                SetStatus(SyncStatus.Stopped, "同期していません");
                throw;
            }

            try
            {
                if (session.IsFirstSync && !settings.DryRun)
                {
                    SetStatus(SyncStatus.Syncing, "初回の同期の内容を確かめています");
                    var plan = await Task.Run(() => session.Engine.SyncOnceAsync(dryRun: true));
                    if (!await confirmFirstSync(plan))
                    {
                        session.Dispose();
                        SetStatus(SyncStatus.Stopped, "初回の同期を取りやめました");
                        return;
                    }
                    SetStatus(SyncStatus.Syncing, "初回の同期をしています");
                    var report = await Task.Run(() => session.Engine.SyncOnceAsync(dryRun: false));
                    session.MarkSynced();
                    SyncCompleted?.Invoke(report);
                }
            }
            catch
            {
                await session.Provider.DisconnectAsync(CancellationToken.None);
                session.Dispose();
                SetStatus(SyncStatus.Error, "初回の同期に失敗しました");
                throw;
            }

            _session = session;
            _service = session.CreateService(settings.DryRun, logger);
            _service.SyncStarted += reason => SetStatus(SyncStatus.Syncing, $"同期しています ({reason})");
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
    public void SyncNow() => _service?.RequestSync("手動");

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
            SetStatus(SyncStatus.Paused, "一時停止しています");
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
            SetStatus(SyncStatus.Stopped, "同期していません");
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
        SetStatus(SyncStatus.Syncing, "同期を始めます");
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
        if (_session is not null)
        {
            await _session.Provider.DisconnectAsync(CancellationToken.None);
            _session.Dispose();
            _session = null;
        }
    }

    private void OnSyncCompleted(string reason, SyncReport report)
    {
        if (!report.DryRun)
        {
            _session?.MarkSynced();
        }
        SyncCompleted?.Invoke(report);
        if (report.HasErrors)
        {
            SetStatus(SyncStatus.Error, $"一部のファイルを同期できませんでした ({DateTime.Now:HH:mm})");
        }
        else
        {
            SetStatus(SyncStatus.Synced, $"{(report.DryRun ? "ドライランで" : "")}同期しました ({DateTime.Now:HH:mm})");
        }
    }

    private void OnSyncFailed(Exception exception, TimeSpan wait)
    {
        SyncFailed?.Invoke(exception);
        var minutes = wait.TotalMinutes >= 1 ? $"{wait.TotalMinutes:0} 分" : $"{wait.TotalSeconds:0} 秒";
        SetStatus(SyncStatus.Error, $"{exception.Message} ({minutes}後にもう一度試します)");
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
