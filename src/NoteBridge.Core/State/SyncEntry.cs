namespace NoteBridge.Core.State;

/// <summary>ファイルとメモの対応付け 1 件 (開発指示書 6.3)</summary>
public sealed class SyncEntry
{
    /// <summary>X-Universally-Unique-Identifier (大文字)</summary>
    public required string NoteUuid { get; init; }

    /// <summary>同期フォルダーからの相対パス</summary>
    public required string RelativePath { get; set; }

    /// <summary>最後に見たメモの版の UID</summary>
    public uint? ImapUid { get; set; }

    public uint? UidValidity { get; set; }

    /// <summary>最後に同期が成立したときの正規化テキストのハッシュ</summary>
    public string? BaseHash { get; set; }

    /// <summary>最後に見たファイルのハッシュ</summary>
    public string? LocalHash { get; set; }

    /// <summary>最後に見たメモのハッシュ (<see cref="ImapUid"/> の版のもの)</summary>
    public string? RemoteHash { get; set; }

    public DateTimeOffset? LastSyncedAt { get; set; }

    /// <summary>どちらかで削除された。レコードは残し、以後は同期しない</summary>
    public bool IsDeleted { get; set; }

    /// <summary>画像入りなどの、上書きしてはいけないメモ</summary>
    public bool IsReadOnly { get; set; }

    /// <summary>同期対象フォルダーにメモが見当たらなかった回数 (続けて 2 回で削除と判断する)</summary>
    public int MissingCount { get; set; }

    /// <summary>競合したときのファイルのハッシュ。null でなければ競合中 (ファイルが変わるまで同期を止める)</summary>
    public string? ConflictLocalHash { get; set; }

    /// <summary>競合ファイルに保存したメモのハッシュ</summary>
    public string? ConflictRemoteHash { get; set; }

    /// <summary>
    /// 同期対象フォルダーに同じメモの版が複数並んでいるのに初めて気付いた時刻。1 つに戻れば null。
    /// iPhone の保存の途中ならすぐに 1 つに戻るので、しばらく並んだままなら競合として扱う
    /// </summary>
    public DateTimeOffset? MultipleVersionsSince { get; set; }

    public bool IsInConflict => ConflictLocalHash is not null;
}
