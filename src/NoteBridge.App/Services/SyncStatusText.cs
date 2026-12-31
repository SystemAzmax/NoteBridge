using NoteBridge.App.Resources;
using NoteBridge.Core.Sync;

namespace NoteBridge.App.Services;

/// <summary>組 1 つの、最後の同期の結果 (トレイの状態に出す分だけ)</summary>
/// <param name="HasErrors">同期できなかったファイルがある</param>
/// <param name="Failure">組の同期を最後までできなかった理由 (フォルダーが見つからないなど)。できたら null</param>
/// <param name="UnsupportedFiles">対応していない文字コードなので、同期していないファイルの数</param>
public sealed record FolderSyncState(bool HasErrors, string? Failure, int UnsupportedFiles)
{
    public static FolderSyncState From(SyncFolderResult result) =>
        new(result.Report.HasErrors, result.Failure?.Message, result.Report.UnsupportedFiles.Count);
}

/// <summary>同期が終わったあとに、トレイの状態に出す文を決める</summary>
public static class SyncStatusText
{
    /// <param name="folders">組ごとの、最後の同期の結果 (今回同期しなかった組も含む)</param>
    /// <param name="time">同期が終わった時刻</param>
    /// <param name="hasSkippedFolder">初回の同期を取りやめて、同期していない組がある</param>
    /// <returns>エラーとして出すかと、状態の文</returns>
    public static (bool IsError, string Message) AfterSync(IReadOnlyCollection<FolderSyncState> folders, string time, bool dryRun, bool hasSkippedFolder)
    {
        if (folders.Select(f => f.Failure).FirstOrDefault(failure => failure is not null) is { } reason)
        {
            return (true, string.Format(Strings.StatusFolderFailed, time, reason));
        }
        if (folders.Any(f => f.HasErrors))
        {
            return (true, string.Format(Strings.StatusPartialFailure, time));
        }

        var status = string.Format(
            dryRun ? Strings.StatusSyncedDryRun : hasSkippedFolder ? Strings.StatusSyncedFirstSyncSkipped : Strings.StatusSynced, time);
        var unsupported = folders.Sum(f => f.UnsupportedFiles);
        return (false, unsupported == 0 ? status : string.Format(Strings.StatusWithUnsupportedFiles, status, unsupported));
    }
}
