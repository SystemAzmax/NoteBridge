using NoteBridge.Core.Notes;

namespace NoteBridge.Core.Services;

/// <summary>
/// 見本モード。ストアの登録情報のスクリーンショットを撮るときに使う (tools/StoreScreenshots、docs/BuildGuide.md)。
/// Debug ビルドで、環境変数 <see cref="EnvironmentVariable"/> に見本のフォルダーを指定したときだけ有効になる。
/// Release ビルド (ストア版) では常に無効。
/// <list type="bullet">
/// <item>データのフォルダーを、見本のフォルダーの data にする (本物の設定・状態 DB・ログには触れない)</item>
/// <item>Gmail に接続せず、見本のフォルダーの notes.json のメモを、メモリー上のメモの置き場所として使う。
/// アプリパスワードは確かめず、IMAP IDLE も使わない</item>
/// </list>
/// notes.json は、メモのフォルダーの名前ごとにメモの本文を並べたもの (例: <c>{ "Notes/Windows": ["買い物リスト\n牛乳"] }</c>)。
/// </summary>
public static class SampleMode
{
    public const string EnvironmentVariable = "NOTEBRIDGE_SAMPLE";

    /// <summary>見本のフォルダー。見本モードでなければ null</summary>
#if DEBUG
    private static readonly string? Folder = Environment.GetEnvironmentVariable(EnvironmentVariable) is { Length: > 0 } folder
        ? Path.GetFullPath(folder)
        : null;
#else
    private static readonly string? Folder = null;
#endif

    public static bool IsEnabled => Folder is not null;

    /// <summary>見本モードのデータのフォルダー。見本モードでなければ null</summary>
    public static string? DataFolder => Folder is null ? null : Path.Combine(Folder, "data");

    /// <summary>メモのフォルダーの見本のメモ。同期を始め直しても同じものを使う (状態 DB と食い違わないように)</summary>
    internal static IMailNoteStore CreateStore(string imapFolder)
    {
#if DEBUG
        if (Folder is null)
        {
            throw new InvalidOperationException("見本モードではありません。");
        }
        return SampleNoteStore.For(Path.Combine(Folder, "notes.json"), imapFolder);
#else
        throw new InvalidOperationException("見本モードは Debug ビルドだけで使えます。");
#endif
    }
}
