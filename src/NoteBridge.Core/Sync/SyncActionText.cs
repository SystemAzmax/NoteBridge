namespace NoteBridge.Core.Sync;

/// <summary>同期の結果を人に見せるときの言葉 (CLI とトレイアプリで使う)</summary>
public static class SyncActionText
{
    public static string Label(SyncActionKind kind) => kind switch
    {
        SyncActionKind.UpdatedRemote => "ファイル → メモ",
        SyncActionKind.UpdatedLocal => "メモ → ファイル",
        SyncActionKind.CreatedRemote => "新しいメモを作成",
        SyncActionKind.CreatedLocal => "新しいファイルを作成",
        SyncActionKind.Linked => "同じ内容のファイルとメモを対応付け",
        SyncActionKind.Merged => "両方で同じ変更",
        SyncActionKind.Conflict => "競合 (メモの内容を競合ファイルに保存)",
        SyncActionKind.ConflictResolved => "競合を解消 (ファイルの内容でメモを更新)",
        SyncActionKind.Renamed => "改名",
        SyncActionKind.DeletedLocal => "メモが削除されたのでファイルを .notebridge/trash へ移動",
        SyncActionKind.DeletedRemote => "ファイルが削除されたのでメモをゴミ箱へ移動",
        SyncActionKind.LocalDeleteNotPropagated => "ファイルが削除された (メモは残し、以後同期しない)",
        SyncActionKind.RemoteMissing => "メモが見当たらない (次も無ければ削除とみなす)",
        SyncActionKind.ReadOnlySkipped => "読み取り専用のメモなので反映しない",
        SyncActionKind.ReadOnlyDetected => "画像などを含む読み取り専用のメモ (ファイルの変更はメモに反映しない)",
        SyncActionKind.EmptyNoteSkipped => "本文が空のメモなのでまだファイルを作らない",
        SyncActionKind.Deferred => "次の同期に回す",
        SyncActionKind.Error => "失敗",
        _ => kind.ToString(),
    };

    /// <summary>1 件を 1 行で表す (例: 「新しいファイルを作成: 買い物.txt」)</summary>
    public static string Describe(SyncAction action)
    {
        var target = action.RelativePath ?? action.Title ?? action.NoteUuid ?? "";
        var detail = action.Detail is null ? "" : $" ({action.Detail})";
        return $"{Label(action.Kind)}: {target}{detail}";
    }
}
