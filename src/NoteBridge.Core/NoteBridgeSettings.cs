using NoteBridge.Core.Resources;
using NoteBridge.Core.Services;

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

    /// <summary>
    /// 同じファイルへの保存イベントが止んでから同期するまでの待ち時間 (ミリ秒)。
    /// IMAP IDLE のリモートの変化の知らせが止んでから同期するまでも、この時間だけ待つ
    /// </summary>
    public int DebounceMilliseconds { get; set; } = 2000;

    /// <summary>
    /// IMAP IDLE で、iPhone での変更をすぐに知る (開発指示書 6.2 の 4)。同期とは別に IMAP の接続をもう 1 本使う。
    /// オフでも、定期同期でリモートの変化を拾う
    /// </summary>
    public bool UseImapIdle { get; set; } = true;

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

    /// <summary>
    /// トレイアプリの画面の言語 (auto: Windows の表示言語、ja: 日本語、en: 英語)。
    /// 自動のとき、表示言語が日本語以外なら英語にする。
    /// 知らない値は auto として扱う (同期には影響しないので、検証のエラーにはしない)
    /// </summary>
    public string Language { get; set; } = AppLanguage.AUTO;

    /// <summary>定期同期の間隔 (下限の 15 秒を下回らない)</summary>
    public TimeSpan PollInterval => TimeSpan.FromSeconds(Math.Max(MinPollIntervalSeconds, PollIntervalSeconds));

    /// <summary>同期できる設定かを確かめ、問題を返す (無ければ空)</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(LocalFolder))
        {
            errors.Add(Strings.SettingsLocalFolderMissing);
        }
        else if (!Directory.Exists(LocalFolder))
        {
            errors.Add(string.Format(Strings.SettingsLocalFolderNotFound, LocalFolder));
        }
        if (Extensions.Count == 0)
        {
            errors.Add(Strings.SettingsExtensionsEmpty);
        }
        if (!Extensions.Any(e => string.Equals(e.TrimStart('.'), NewFileExtension.TrimStart('.'), StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add(string.Format(Strings.SettingsNewFileExtensionNotIncluded, NewFileExtension));
        }
        if (string.IsNullOrWhiteSpace(Imap.UserName))
        {
            errors.Add(Strings.SettingsUserNameMissing);
        }
        if (string.IsNullOrWhiteSpace(Imap.Folder))
        {
            errors.Add(Strings.SettingsFolderMissing);
        }
        else if (!Notes.ImapFolders.IsSyncable(Imap.Folder))
        {
            errors.Add(string.Format(Strings.SettingsFolderNotAllowed, Imap.Folder));
        }
        try
        {
            Local.TextFileFormat.ForNewFile(NewFileEncoding, NewFileNewLine);
        }
        catch (ArgumentException ex)
        {
            errors.Add(string.Format(Strings.SettingsFileFormatInvalid, NewFileEncoding, NewFileNewLine, ex.Message));
        }
        return errors;
    }

    /// <summary>
    /// 同期対象 (ローカルフォルダーと IMAP フォルダー) を表す文字列。
    /// 状態 DB に記録し、設定が変わったときに別の対象の状態で同期しないようにする。
    /// </summary>
    public string DescribeSyncTarget() =>
        $"{Path.GetFullPath(LocalFolder).TrimEnd('\\', '/')}|{Imap.UserName.Trim()}@{Imap.Host.Trim()}:{Imap.Port}/{Imap.Folder.Trim()}".ToLowerInvariant();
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
