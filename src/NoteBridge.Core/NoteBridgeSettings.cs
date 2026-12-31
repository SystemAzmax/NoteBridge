using System.Text.Json.Serialization;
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

    /// <summary>定期同期の間隔の上限 (秒。1 日)。約 49.7 日を超えると、待つ時間としてタイマーに渡せない</summary>
    public const int MaxPollIntervalSeconds = 86_400;

    /// <summary>
    /// 同期するフォルダーの組の上限。組ごとに IMAP IDLE の接続を 1 本使い、
    /// Gmail は 1 つのアカウントで同時に 15 本までなので、iPhone などの分を残す
    /// </summary>
    public const int MaxFolders = 5;

    /// <summary>新しく足す組のメモのフォルダーの初期値</summary>
    public const string DefaultImapFolder = "Notes/Windows";

    /// <summary>同期するフォルダーの組 (ローカルのフォルダー ⇔ メモのフォルダー)。1〜<see cref="MaxFolders"/> 組</summary>
    public List<SyncFolderSettings> Folders { get; set; } = [];

    /// <summary>
    /// 古い形式 (組が 1 つだけ) の同期するフォルダー。読み込んだら <see cref="MigrateLegacyFolder"/> で <see cref="Folders"/> へ移す。
    /// 新しく書く設定ファイルには出さない
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LocalFolder { get; set; }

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
    /// IMAP IDLE で、iPhone での変更をすぐに知る (開発指示書 6.2 の 4)。同期とは別に、組ごとに IMAP の接続を 1 本使う。
    /// オフでも、定期同期でリモートの変化を拾う
    /// </summary>
    public bool UseImapIdle { get; set; } = true;

    /// <summary>ローカルで消したファイルのメモをゴミ箱へ移すか。既定は移さない</summary>
    public bool PropagateLocalDeletes { get; set; }

    /// <summary>新規ファイルの文字コード (utf-8、utf-8-bom、shift_jis)。既存のファイルは元の文字コードを保つ</summary>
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

    /// <summary>
    /// トレイアプリの画面のテーマ (light: ライト、dark: ダーク、空: Windows の設定に合わせる)。
    /// 知らない値は Windows の設定に合わせる (<see cref="AppAppearance.ThemeFromSettingValue"/>)
    /// </summary>
    public string Theme { get; set; } = "";

    /// <summary>定期同期の間隔 (下限の 15 秒を下回らず、上限の 1 日を超えない)</summary>
    public TimeSpan PollInterval => TimeSpan.FromSeconds(Math.Clamp(PollIntervalSeconds, MinPollIntervalSeconds, MaxPollIntervalSeconds));

    /// <summary>
    /// 古い形式の設定 (LocalFolder と Imap.Folder の 1 組) を、<see cref="Folders"/> の 1 組目に移す。
    /// Folders がすでにあれば、古い形式の項目は捨てる
    /// </summary>
    public void MigrateLegacyFolder()
    {
        if (Folders.Count == 0 && !string.IsNullOrWhiteSpace(LocalFolder))
        {
            Folders.Add(new SyncFolderSettings
            {
                LocalFolder = LocalFolder,
                ImapFolder = string.IsNullOrWhiteSpace(Imap.Folder) ? DefaultImapFolder : Imap.Folder,
            });
        }
        LocalFolder = null;
        Imap.Folder = null;
    }

    /// <summary>
    /// 手で書いた設定ファイルなどの、使えない値を既定値に直す (読み込んだあとに呼ぶ)。
    /// 新しいファイルの文字コードは、1.1.0 までは自由に入れられたが、使えない値のファイルは正しく読み直せなかったので、utf-8 にする
    /// </summary>
    public void ReplaceUnusableValues()
    {
        var defaults = new NoteBridgeSettings();
        Folders ??= [];
        Folders.RemoveAll(f => f is null);
        Extensions ??= defaults.Extensions;
        Extensions.RemoveAll(e => e is null);
        foreach (var folder in Folders)
        {
            folder.LocalFolder ??= "";
            folder.ImapFolder ??= "";
            folder.Files ??= [];
            folder.Files.RemoveAll(f => f is null);
        }
        Imap ??= defaults.Imap;
        Imap.Host ??= defaults.Imap.Host;
        Imap.UserName ??= "";
        NewFileEncoding = Local.TextFileFormat.NewFileEncodingName(NewFileEncoding ?? "") ?? defaults.NewFileEncoding;
        NewFileNewLine ??= defaults.NewFileNewLine;
        NewFileExtension ??= defaults.NewFileExtension;
        Language ??= defaults.Language;
        Theme ??= defaults.Theme;
    }

    /// <summary>同期できる設定かを確かめ、問題を返す (無ければ空)</summary>
    /// <param name="requireLocalFolders">
    /// ローカルのフォルダーが今あるかも確かめる。
    /// 同期を始めるときは false にする (つながっていないネットワーク ドライブなどは、その組だけのエラーにして、見えるようになったら同期する)
    /// </param>
    public IReadOnlyList<string> Validate(bool requireLocalFolders = true)
    {
        var errors = new List<string>();
        if (Folders.Count == 0)
        {
            errors.Add(Strings.SettingsFoldersEmpty);
        }
        else if (Folders.Count > MaxFolders)
        {
            errors.Add(string.Format(Strings.SettingsFoldersTooMany, MaxFolders));
        }
        for (var i = 0; i < Folders.Count; i++)
        {
            var prefix = string.Format(Strings.SettingsFolderPrefix, i + 1);
            errors.AddRange(ValidateFolder(i, requireLocalFolders).Select(e => prefix + e));
        }
        if (Extensions.Count == 0)
        {
            errors.Add(Strings.SettingsExtensionsEmpty);
        }
        if (!IsTargetExtension(NewFileExtension))
        {
            errors.Add(string.Format(Strings.SettingsNewFileExtensionNotIncluded, NewFileExtension));
        }
        if (string.IsNullOrWhiteSpace(Imap.UserName))
        {
            errors.Add(Strings.SettingsUserNameMissing);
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

    /// <summary>組 1 つの問題。ほかの組と同じフォルダーを使っていないかも確かめる (前の組と重なったら、後の組の問題にする)</summary>
    private IEnumerable<string> ValidateFolder(int index, bool requireLocalFolders)
    {
        var folder = Folders[index];
        if (string.IsNullOrWhiteSpace(folder.LocalFolder))
        {
            yield return Strings.SettingsLocalFolderMissing;
        }
        else if (requireLocalFolders && !Directory.Exists(folder.LocalFolder))
        {
            yield return string.Format(Strings.SettingsLocalFolderNotFound, folder.LocalFolder);
        }
        else if (Folders.Take(index).FirstOrDefault(f => SameLocalFolder(f.LocalFolder, folder.LocalFolder)) is { } sameLocal)
        {
            yield return string.Format(Strings.SettingsLocalFolderDuplicate, folder.LocalFolder, Folders.IndexOf(sameLocal) + 1);
        }

        if (string.IsNullOrWhiteSpace(folder.ImapFolder))
        {
            yield return Strings.SettingsFolderMissing;
        }
        else if (!Notes.ImapFolders.IsSyncable(folder.ImapFolder))
        {
            yield return string.Format(Strings.SettingsFolderNotAllowed, folder.ImapFolder);
        }
        else if (Folders.Take(index).FirstOrDefault(f => SameImapFolder(f.ImapFolder, folder.ImapFolder)) is { } sameImap)
        {
            yield return string.Format(Strings.SettingsImapFolderDuplicate, folder.ImapFolder, Folders.IndexOf(sameImap) + 1);
        }

        if (!folder.AllFiles)
        {
            if (folder.Files.Count == 0)
            {
                yield return Strings.SettingsFilesEmpty;
            }
            foreach (var name in folder.Files.Where(n => !IsFileName(n) || !IsTargetExtension(Path.GetExtension(n))))
            {
                yield return string.Format(Strings.SettingsFileNameInvalid, name);
            }
        }
    }

    private bool IsTargetExtension(string extension) =>
        Extensions.Any(e => string.Equals(e.Trim().TrimStart('.'), extension.Trim().TrimStart('.'), StringComparison.OrdinalIgnoreCase));

    /// <summary>フォルダーの中のファイル名か (サブフォルダーやパスは使えない)</summary>
    private static bool IsFileName(string name) =>
        !string.IsNullOrWhiteSpace(name) && Path.GetFileName(name) == name && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private static bool SameLocalFolder(string a, string b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
        {
            return false;
        }
        try
        {
            return string.Equals(NormalizeLocalFolder(a), NormalizeLocalFolder(b), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static bool SameImapFolder(string a, string b) =>
        string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string NormalizeLocalFolder(string folder) => Path.GetFullPath(folder).TrimEnd('\\', '/');

    /// <summary>
    /// 組の同期対象 (ローカルフォルダーと IMAP フォルダー) を表す文字列。状態 DB を組ごとに分けるのに使い、
    /// 状態 DB にも記録して、別の対象の状態で同期しないようにする。
    /// 同期するファイルの選び方は含めない (選び直しても対応付けはそのまま使う)
    /// </summary>
    public string DescribeSyncTarget(SyncFolderSettings folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return $"{NormalizeLocalFolder(folder.LocalFolder)}|{Imap.UserName.Trim()}@{Imap.Host.Trim()}:{Imap.Port}/{folder.ImapFolder.Trim()}".ToLowerInvariant();
    }
}

/// <summary>同期するフォルダーの組 1 つ (ローカルのフォルダー ⇔ メモのフォルダー)</summary>
public sealed class SyncFolderSettings
{
    /// <summary>同期するローカルのフォルダー。サブフォルダーは同期しない</summary>
    public string LocalFolder { get; set; } = "";

    /// <summary>同期する IMAP フォルダー (例: Notes/Windows)。このフォルダーの外のメモは読みも書きもしない</summary>
    public string ImapFolder { get; set; } = "";

    /// <summary>
    /// フォルダーのファイルをすべて同期する。false なら <see cref="Files"/> で選んだファイルだけを同期し、
    /// iPhone で作った新しいメモからはファイルを作らない
    /// </summary>
    public bool AllFiles { get; set; } = true;

    /// <summary>同期するファイルの名前 (<see cref="AllFiles"/> が false のとき)</summary>
    public List<string> Files { get; set; } = [];

    /// <summary>同期するファイルの名前。すべて同期するなら null</summary>
    [JsonIgnore]
    public IReadOnlyCollection<string>? SelectedFiles => AllFiles ? null : Files;
}

/// <summary>メモを保存している Gmail の IMAP の接続先</summary>
public sealed class ImapSettings
{
    public string Host { get; set; } = "imap.gmail.com";

    public int Port { get; set; } = 993;

    /// <summary>Gmail のアドレス</summary>
    public string UserName { get; set; } = "";

    /// <summary>
    /// 古い形式 (組が 1 つだけ) の同期する IMAP フォルダー。読み込んだら <see cref="NoteBridgeSettings.Folders"/> へ移す。
    /// 新しく書く設定ファイルには出さない
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Folder { get; set; }
}
