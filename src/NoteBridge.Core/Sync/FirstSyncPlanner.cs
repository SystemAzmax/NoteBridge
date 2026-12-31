using Microsoft.Extensions.Logging;
using NoteBridge.Core.Notes;

namespace NoteBridge.Core.Sync;

/// <summary>初回の同期で、組 1 つがすること (ドライランの結果)</summary>
/// <param name="Failure">調べられなかった理由 (フォルダーが見つからないなど)。<see cref="Plan"/> にもエラーとして入れる</param>
public sealed record FirstSyncPlan(SyncFolderSession Folder, SyncReport Plan, Exception? Failure = null);

/// <summary>
/// 初回の同期がまだの組が、これからすることを調べる (開発指示書 7 章の、初回の同期の確認)。
/// 接続できなければ、ふだんの同期 (<see cref="SyncService"/>) と同じに待ってからやり直す。
/// 組だけの失敗 (フォルダーが見つからないなど) は、その組の結果に入れて、ほかの組を続ける
/// </summary>
public static class FirstSyncPlanner
{
    /// <param name="resetConnection">接続を捨てる処理 (次に試すときに接続し直す)</param>
    /// <param name="starting">調べ始める (やり直すたびに呼ぶ)</param>
    /// <param name="failed">接続できなかった (次に試すまでの待ち時間)</param>
    public static async Task<IReadOnlyList<FirstSyncPlan>> PlanAsync(IReadOnlyList<SyncFolderSession> folders, SyncServiceOptions options,
        Action resetConnection, ILogger logger, Action starting, Action<Exception, TimeSpan> failed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(options);

        for (var failures = 1; ; failures++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            starting();
            try
            {
                var plans = new List<FirstSyncPlan>();
                foreach (var folder in folders)
                {
                    plans.Add(await PlanFolderAsync(folder, logger, cancellationToken));
                }
                return plans;
            }
            catch (NoteStoreConnectionException ex)
            {
                resetConnection();
                var wait = options.WaitAfter(ex, failures);
                logger.LogError(ex, "初回の同期の内容を確かめられませんでした。{Wait} 後にもう一度試します", wait);
                failed(ex, wait);
                await Task.Delay(wait, cancellationToken);
            }
        }
    }

    private static async Task<FirstSyncPlan> PlanFolderAsync(SyncFolderSession folder, ILogger logger, CancellationToken cancellationToken)
    {
        try
        {
            return new FirstSyncPlan(folder, await folder.Engine.SyncOnceAsync(dryRun: true, cancellationToken));
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or NoteStoreConnectionException))
        {
            logger.LogError(ex, "初回の同期の内容を確かめられませんでした: {Folder}", folder.Name);
            var report = new SyncReport(dryRun: true);
            report.Actions.Add(new SyncAction(SyncActionKind.Error, null, null, null, ex.Message));
            return new FirstSyncPlan(folder, report, ex);
        }
    }
}
