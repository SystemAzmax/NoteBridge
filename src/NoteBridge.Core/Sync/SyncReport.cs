namespace NoteBridge.Core.Sync;

/// <summary>同期でしたこと (ドライランではする予定のこと) の種類</summary>
public enum SyncActionKind
{
    /// <summary>ファイルの変更をメモに反映した</summary>
    UpdatedRemote,

    /// <summary>メモの変更をファイルに反映した</summary>
    UpdatedLocal,

    /// <summary>新しいファイルからメモを作った</summary>
    CreatedRemote,

    /// <summary>新しいメモからファイルを作った</summary>
    CreatedLocal,

    /// <summary>同じ内容のファイルとメモを対応付けた (初回の突き合わせ)</summary>
    Linked,

    /// <summary>両方で変わっていたので、変更を合わせた記録だけ更新した (内容は同じ)</summary>
    Merged,

    /// <summary>競合した。メモの内容を競合ファイルに保存した</summary>
    Conflict,

    /// <summary>競合中のファイルが保存し直されたので、その内容でメモを更新して競合を終えた</summary>
    ConflictResolved,

    /// <summary>ファイルの改名を対応付けに反映した</summary>
    Renamed,

    /// <summary>メモが削除されたので、ファイルを .notebridge/trash/ へ移した</summary>
    DeletedLocal,

    /// <summary>ファイルが削除されたので、メモをゴミ箱へ移した</summary>
    DeletedRemote,

    /// <summary>ファイルが削除された。設定によりメモはそのままにし、以後同期しない</summary>
    LocalDeleteNotPropagated,

    /// <summary>メモが同期対象フォルダーに見当たらない (1 回目。続けて見当たらなければ削除と判断する)</summary>
    RemoteMissing,

    /// <summary>読み取り専用のメモなので、ファイルの変更をメモに反映しなかった</summary>
    ReadOnlySkipped,

    /// <summary>画像などを含む、読み取り専用のメモを見つけた (新しく見つけたときと、読み取り専用に変わったとき)</summary>
    ReadOnlyDetected,

    /// <summary>本文が空のメモ (iPhone で作った直後) なので、まだファイルを作らなかった</summary>
    EmptyNoteSkipped,

    /// <summary>ファイルの文字コードで書けない文字 (Shift_JIS の絵文字など) があるので、UTF-8 (BOM 付き) に変えて書いた</summary>
    EncodingChanged,

    /// <summary>対応していない文字コードのファイルなので、同期しなかった (新しく見つけたとき)</summary>
    UnsupportedEncoding,

    /// <summary>メモかファイルが処理の途中で変わった・使用中だったので、次の同期に回した</summary>
    Deferred,

    /// <summary>失敗した</summary>
    Error,
}

/// <summary>同期でしたこと 1 件</summary>
/// <param name="Title">メモのタイトル (ログに出してよいのはタイトルと UUID まで)</param>
public sealed record SyncAction(SyncActionKind Kind, string? RelativePath, string? NoteUuid, string? Title, string? Detail = null);

/// <summary>1 回の同期の結果</summary>
public sealed class SyncReport
{
    public SyncReport(bool dryRun) => DryRun = dryRun;

    /// <summary>ドライラン (何も書き込んでいない)</summary>
    public bool DryRun { get; }

    public List<SyncAction> Actions { get; } = [];

    /// <summary>
    /// 対応していない文字コードなので、同期していないファイル。
    /// <see cref="SyncActionKind.UnsupportedEncoding"/> は新しく見つけたときだけなので、続けて見つけているものも含めて状態に出すのに使う
    /// </summary>
    public List<string> UnsupportedFiles { get; } = [];

    /// <summary>
    /// メモを作った・対応付けたファイルと、そのとき読んだ内容のハッシュ。
    /// そのファイルの保存のイベントが同期のあとに来たとき、同期し直さなくてよいかを見分けるのに使う
    /// </summary>
    internal Dictionary<string, string> LinkedHashes { get; } = new(StringComparer.OrdinalIgnoreCase);

    public IEnumerable<SyncAction> Of(SyncActionKind kind) => Actions.Where(a => a.Kind == kind);

    public bool HasErrors => Actions.Any(a => a.Kind == SyncActionKind.Error);
}
