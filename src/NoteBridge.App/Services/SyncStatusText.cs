using System.Globalization;
using NoteBridge.App.Resources;
using NoteBridge.Core.Sync;

namespace NoteBridge.App.Services;

/// <summary>組 1 つの、最後の同期の結果 (トレイの状態に出す分だけ)</summary>
/// <param name="HasErrors">同期できなかったファイルがある</param>
/// <param name="Failure">組の同期を最後までできなかった理由 (フォルダーが見つからないなど)。できたら null</param>
/// <param name="UnsupportedFiles">対応していない文字コードなので、同期していないファイルの数</param>
public sealed record FolderSyncState(bool HasErrors, string? Failure, int UnsupportedFiles)
{
    /// <summary>状態の文に出すパスの長さの上限 (件数と理由が、ツールチップの 120 文字に収まるようにする)</summary>
    private const int MaxPathLength = 24;

    public static FolderSyncState From(SyncFolderResult result) => From(result.Report, result.Failure, result.Folder.Local.Root);

    /// <param name="root">組のフォルダー。理由の文にあれば、どの組か分かるように後ろの方を残して短くする (全部はログに出る)</param>
    public static FolderSyncState From(SyncReport report, Exception? failure, string root)
    {
        root = Path.TrimEndingDirectorySeparator(root);
        return new(report.HasErrors, failure?.Message.Replace(root, ShortenPath(root), StringComparison.OrdinalIgnoreCase), report.UnsupportedFiles.Count);
    }

    /// <summary>長いパスの前の方を「…」にする (絵文字や、結合文字の付いた文字の途中では切らない)</summary>
    private static string ShortenPath(string path)
    {
        if (path.Length <= MaxPathLength)
        {
            return path;
        }
        var earliest = path.Length - MaxPathLength + 1;
        var start = StringInfo.ParseCombiningCharacters(path).FirstOrDefault(i => i >= earliest, earliest);
        if (char.IsLowSurrogate(path[start]))
        {
            // 残せる長さより長い、つないだ絵文字で終わる。文字の途中で切るしかないが、サロゲート ペアの半分は残さない
            start++;
        }
        return "…" + path[start..];
    }
}

/// <summary>同期が終わったあとに、トレイの状態に出す文を決める</summary>
public static class SyncStatusText
{
    /// <summary>メニューに出す文の長さの上限 (件数が無ければ、同期できない理由の、短くしたパスの最後まで入る)</summary>
    private const int MaxMenuLength = 72;

    /// <summary>ツールチップに出す文の長さの上限 (Windows の上限は 127 文字)</summary>
    private const int MaxTooltipLength = 120;

    /// <summary>トレイのメニューに出す文</summary>
    public static string ForMenu(string message) => Truncate(message, MaxMenuLength);

    /// <summary>トレイのアイコンのツールチップに出す文</summary>
    public static string ForTooltip(string productName, string message) => Truncate($"{productName} - {message}", MaxTooltipLength);

    private static string Truncate(string text, int maxLength) => text.Length > maxLength ? text[..maxLength] + "…" : text;

    /// <param name="folders">組ごとの、最後の同期の結果 (今回同期しなかった組も含む)</param>
    /// <param name="time">同期が終わった時刻</param>
    /// <param name="hasSkippedFolder">初回の同期を取りやめて、同期していない組がある</param>
    /// <returns>エラーとして出すかと、状態の文</returns>
    public static (bool IsError, string Message) AfterSync(IReadOnlyCollection<FolderSyncState> folders, string time, bool dryRun, bool hasSkippedFolder)
    {
        var failure = folders.Select(f => f.Failure).FirstOrDefault(f => f is not null);
        var isError = failure is not null || folders.Any(f => f.HasErrors);
        var message = string.Format(failure is not null ? Strings.StatusFolderFailed
            : isError ? Strings.StatusPartialFailure
            : dryRun ? Strings.StatusSyncedDryRun
            : Strings.StatusSynced, time);

        // メニューとツールチップでは長い文の後ろが切れるので、件数を先に出し、長さの決まらない理由 (フォルダーのパスなど) は最後に出す
        if (folders.Sum(f => f.UnsupportedFiles) is > 0 and var unsupported)
        {
            message = string.Format(Strings.StatusWithUnsupportedFiles, message, unsupported);
        }
        if (failure is not null)
        {
            message = string.Format(Strings.StatusWithReason, message, failure);
        }
        else if (hasSkippedFolder && !isError && !dryRun)
        {
            message = string.Format(Strings.StatusWithFirstSyncSkipped, message);
        }
        return (isError, message);
    }
}
