using NoteBridge.Core.Resources;

namespace NoteBridge.Core.Sync;

/// <summary>同期の結果を人に見せるときの言葉 (CLI とトレイアプリで使う。表示言語に合わせる)</summary>
public static class SyncActionText
{
    public static string Label(SyncActionKind kind) => kind switch
    {
        SyncActionKind.UpdatedRemote => Strings.SyncActionUpdatedRemote,
        SyncActionKind.UpdatedLocal => Strings.SyncActionUpdatedLocal,
        SyncActionKind.CreatedRemote => Strings.SyncActionCreatedRemote,
        SyncActionKind.CreatedLocal => Strings.SyncActionCreatedLocal,
        SyncActionKind.Linked => Strings.SyncActionLinked,
        SyncActionKind.Merged => Strings.SyncActionMerged,
        SyncActionKind.Conflict => Strings.SyncActionConflict,
        SyncActionKind.ConflictResolved => Strings.SyncActionConflictResolved,
        SyncActionKind.Renamed => Strings.SyncActionRenamed,
        SyncActionKind.DeletedLocal => Strings.SyncActionDeletedLocal,
        SyncActionKind.DeletedRemote => Strings.SyncActionDeletedRemote,
        SyncActionKind.LocalDeleteNotPropagated => Strings.SyncActionLocalDeleteNotPropagated,
        SyncActionKind.RemoteMissing => Strings.SyncActionRemoteMissing,
        SyncActionKind.ReadOnlySkipped => Strings.SyncActionReadOnlySkipped,
        SyncActionKind.ReadOnlyDetected => Strings.SyncActionReadOnlyDetected,
        SyncActionKind.EmptyNoteSkipped => Strings.SyncActionEmptyNoteSkipped,
        SyncActionKind.EncodingChanged => Strings.SyncActionEncodingChanged,
        SyncActionKind.UnsupportedEncoding => Strings.SyncActionUnsupportedEncoding,
        SyncActionKind.Deferred => Strings.SyncActionDeferred,
        SyncActionKind.Error => Strings.SyncActionError,
        _ => kind.ToString(),
    };

    /// <summary>1 件を 1 行で表す (例: 「新しいファイルを作成: 買い物.txt」)。組だけの失敗など、対象の無いものは理由だけを付ける</summary>
    public static string Describe(SyncAction action)
    {
        var target = action.RelativePath ?? action.Title ?? action.NoteUuid;
        if (target is null)
        {
            return $"{Label(action.Kind)}: {action.Detail}";
        }
        var detail = action.Detail is null ? "" : $" ({action.Detail})";
        return $"{Label(action.Kind)}: {target}{detail}";
    }
}
