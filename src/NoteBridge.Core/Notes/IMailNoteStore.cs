using NoteBridge.Core.Resources;

namespace NoteBridge.Core.Notes;

/// <summary>同期対象フォルダーにあるメモ 1 件の識別情報。本文は含まない</summary>
/// <param name="Uuid">X-Universally-Unique-Identifier (大文字)</param>
/// <param name="Uid">最後に追加された版 (UID が最も大きいもの) の UID</param>
/// <param name="OlderUids">
/// 同じ UUID のほかの版で、まだフォルダーに残っているものの UID。
/// iPhone の保存の途中 (古い版のラベルを外す前) や、iPhone と NoteBridge が同時に書いた分岐のときにある
/// </param>
/// <param name="CreatedAt">X-Mail-Created-Date</param>
public sealed record RemoteNoteInfo(string Uuid, uint Uid, uint UidValidity, IReadOnlyList<uint> OlderUids, DateTimeOffset? CreatedAt)
{
    /// <summary>この UUID のメッセージすべての UID</summary>
    public IEnumerable<uint> AllUids => OlderUids.Prepend(Uid);
}

/// <summary>
/// メモの置き場所 (IMAP のフォルダー)。同期エンジンはこれを通してだけメモを読み書きする。
/// 実装は設定で指定した 1 つのフォルダーの外を読み書きしない (ゴミ箱への移動を除く)。
/// </summary>
public interface IMailNoteStore
{
    /// <summary>メモの一覧 (UUID ごとに 1 件。並んでいる版の UID も含める)。Apple メモでないメッセージは含めない</summary>
    Task<IReadOnlyList<RemoteNoteInfo>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>メモの内容を読む</summary>
    Task<NoteContent> GetAsync(RemoteNoteInfo note, CancellationToken cancellationToken = default);

    /// <summary>新しいメモを作る</summary>
    Task<RemoteNoteInfo> CreateAsync(string text, CancellationToken cancellationToken = default);

    /// <summary>
    /// メモを更新する。新しい版を追加してから、古い版をゴミ箱へ移す (開発指示書 5.3)。
    /// 一覧を取ったあとに別の版が追加されていたら (iPhone で編集中など)、何もせずに <see cref="RemoteNoteChangedException"/> を投げる。
    /// </summary>
    Task<RemoteNoteInfo> UpdateAsync(RemoteNoteInfo note, string text, CancellationToken cancellationToken = default);

    /// <summary>
    /// 並んでいる版のうち 1 つを残し、ほかをゴミ箱へ移す。新しい版は足さないので、移すのに失敗してやり直しても、版は増えない
    /// </summary>
    /// <param name="uid">残す版の UID</param>
    Task<RemoteNoteInfo> KeepVersionAsync(RemoteNoteInfo note, uint uid, CancellationToken cancellationToken = default);

    /// <summary>メモ (すべての版) をゴミ箱へ移す。完全には削除しない</summary>
    Task TrashAsync(RemoteNoteInfo note, CancellationToken cancellationToken = default);
}

/// <summary>メモの置き場所に接続できない (ネットワークが切れた、認証できないなど)。その回の同期は打ち切る</summary>
public sealed class NoteStoreConnectionException(string message, Exception innerException, bool isAuthenticationFailure)
    : Exception(message, innerException)
{
    /// <summary>認証の失敗 (アプリパスワードの誤りなど)。繰り返しても直らない</summary>
    public bool IsAuthenticationFailure { get; } = isAuthenticationFailure;
}

/// <summary>更新しようとしたメモに、一覧を取ったあとで別の版が追加されていた</summary>
public sealed class RemoteNoteChangedException(string uuid)
    : Exception(string.Format(Strings.RemoteNoteChanged, uuid))
{
    public string Uuid { get; } = uuid;
}
