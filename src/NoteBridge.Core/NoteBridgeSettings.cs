namespace NoteBridge.Core;

/// <summary>
/// アプリの設定 (%LOCALAPPDATA%\NoteBridge\settings.json)。
/// アプリパスワードはここに持たず、Windows の資格情報マネージャーに保存する。
/// </summary>
public sealed class NoteBridgeSettings
{
    /// <summary>定期同期の間隔の下限 (秒)</summary>
    public const int MinPollIntervalSeconds = 15;

    /// <summary>同期するローカルのフォルダー。サブフォルダーは同期しない。初回設定で選ばせる</summary>
    public string LocalFolder { get; set; } = "";

    /// <summary>同期するファイルの拡張子</summary>
    public List<string> Extensions { get; set; } = [".txt", ".md"];

    public ImapSettings Imap { get; set; } = new();

    /// <summary>リモートを含むフル照合の間隔 (秒)</summary>
    public int PollIntervalSeconds { get; set; } = 60;

    /// <summary>同じファイルへの保存イベントが止んでから同期するまでの待ち時間 (ミリ秒)</summary>
    public int DebounceMilliseconds { get; set; } = 2000;

    /// <summary>ローカルで消したファイルのメモをゴミ箱へ移すか。既定は移さない</summary>
    public bool PropagateLocalDeletes { get; set; }

    /// <summary>新規ファイルの文字コード。既存のファイルは元の文字コードを保つ</summary>
    public string NewFileEncoding { get; set; } = "utf-8";

    /// <summary>新規ファイルの改行コード (CRLF または LF)。既存のファイルは元の改行コードを保つ</summary>
    public string NewFileNewLine { get; set; } = "CRLF";

    /// <summary>iPhone で作った新しいメモから作るファイルの拡張子。Extensions に含まれる値にする</summary>
    public string NewFileExtension { get; set; } = ".txt";

    /// <summary>ローカルファイルを上書きする前に .notebridge/history/ に残す世代数</summary>
    public int HistoryGenerations { get; set; } = 10;

    public bool StartWithWindows { get; set; }

    /// <summary>変更内容をログに出すだけで、ファイルにもメモにも書き込まない</summary>
    public bool DryRun { get; set; }
}

/// <summary>メモを保存している Gmail の IMAP の接続先</summary>
public sealed class ImapSettings
{
    public string Host { get; set; } = "imap.gmail.com";

    public int Port { get; set; } = 993;

    /// <summary>Gmail のアドレス</summary>
    public string UserName { get; set; } = "";

    /// <summary>同期する IMAP フォルダー。このフォルダーの外のメモは読みも書きもしない</summary>
    public string Folder { get; set; } = "Notes/Windows";
}
