using Microsoft.Extensions.Logging;
using NoteBridge.Core.Notes;

namespace NoteBridge.Core.Sync;

/// <summary>初回の同期で、組 1 つがすること (ドライランの結果)</summary>
/// <param name="Failure">調べられなかった理由 (フォルダーが見つからないなど)。<see cref="Plan"/> にもエラーとして入れる</param>
public sealed record FirstSyncPlan(SyncFolderSession Folder, SyncReport Plan, Exception? Failure = null);

/// <summary>
/// 初回の同期がまだの組が、これからすることを調べる (開発指示書 7 章の、初回の同期の確認)。
/// 接続できなければ、ふだんの同期 (<see cref="SyncService"/>) と同じに待ってからやり直す。
/// 組だけの失敗 (フォルダーが見つからないなど) は、その組の結果に入れて、ほかの組を続ける。
/// 同期できる組が 1 つも無ければ、これも待ってからやり直す (起動したときに、ネットワーク ドライブがまだつながっていないなど)
/// </summary>
public static class FirstSyncPlanner
{
    /// <param name="hasOtherFolders">ほかに、初回の同期が済んだ組がある (<paramref name="folders"/> がすべて失敗しても、待たずに返す)</param>
    /// <param name="resetConnection">接続を捨てる処理 (次に試すときに接続し直す)</param>
    /// <param name="starting">調べ始める (やり直すたびに呼ぶ)</param>
    /// <param name="failed">接続できなかったか、同期できる組が無かった (次に試すまでの待ち時間)</param>
    public static async Task<IReadOnlyList<FirstSyncPlan>> PlanAsync(IReadOnlyList<SyncFolderSession> folders, bool hasOtherFolders, SyncServiceOptions options,
        Action resetConnection, ILogger logger, Action starting, Action<Exception, TimeSpan> failed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(options);

        for (var failures = 1; ; failures++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            starting();
            Exception failure;
            try
            {
                var plans = new List<FirstSyncPlan>();
                foreach (var folder in folders)
                {
                    plans.Add(await PlanFolderAsync(folder, logger, cancellationToken));
                }
                if (hasOtherFolders || plans.Count == 0 || plans.Exists(p => p.Failure is null))
                {
                    return plans;
                }
                failure = plans[0].Failure!;
            }
            catch (NoteStoreConnectionException ex)
            {
                resetConnection();
                failure = ex;
            }
            var wait = options.WaitAfter(failure, failures);
            logger.LogError(failure, "初回の同期の内容を確かめられませんでした。{Wait} 後にもう一度試します", wait);
            failed(failure, wait);
            await Task.Delay(wait, cancellationToken);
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
            logger.LogWarning(ex, "初回の同期の内容を確かめられませんでした: {Folder}", folder.Name);
            var report = new SyncReport(dryRun: true);
            report.Actions.Add(new SyncAction(SyncActionKind.Error, null, null, null, ex.Message));
            return new FirstSyncPlan(folder, report, ex);
        }
    }
}
