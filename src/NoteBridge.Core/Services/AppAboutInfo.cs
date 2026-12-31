using System.Globalization;
using NoteBridge.Core.Resources;

namespace NoteBridge.Core.Services;

/// <summary>
/// 「このアプリについて」に表示する文と、「アプリの情報」のボタンが開くページの URL を作成するクラスです。
/// </summary>
public static class AppAboutInfo
{
    /// <summary>日本語の使い方ガイドのファイル名。</summary>
    private const string USER_GUIDE_JA_FILE_NAME = "UserGuide_ja.md";

    /// <summary>英語の使い方ガイドのファイル名。日本語以外の言語では、こちらを開きます。</summary>
    private const string USER_GUIDE_EN_FILE_NAME = "UserGuide.md";

    /// <summary>日本語のリリースノートのファイル名。</summary>
    private const string RELEASE_NOTES_JA_FILE_NAME = "ReleaseNotes_ja.md";

    /// <summary>英語のリリースノートのファイル名。日本語以外の言語では、こちらを開きます。</summary>
    private const string RELEASE_NOTES_EN_FILE_NAME = "ReleaseNotes.md";

    /// <summary>
    /// 表示言語に合わせて、使い方ガイドの URL を作成します。
    /// 日本語の場合は日本語版、それ以外の言語の場合は英語版のガイドを返します。
    /// </summary>
    /// <param name="baseUrl">ガイドのあるフォルダーの URL（例: https://github.com/SystemAzmax/AppRoulette/blob/main/docs）。</param>
    /// <param name="culture">表示言語。</param>
    /// <returns>使い方ガイドの URL。</returns>
    public static string CreateUserGuideUrl(string baseUrl, CultureInfo culture) =>
        CreateDocumentUrl(baseUrl, culture, USER_GUIDE_JA_FILE_NAME, USER_GUIDE_EN_FILE_NAME);

    /// <summary>
    /// 表示言語に合わせて、リリースノートの URL を作成します。
    /// 日本語の場合は日本語版、それ以外の言語の場合は英語版のリリースノートを返します。
    /// </summary>
    /// <param name="baseUrl">リリースノートのあるフォルダーの URL（使い方ガイドと同じ）。</param>
    /// <param name="culture">表示言語。</param>
    /// <returns>リリースノートの URL。</returns>
    public static string CreateReleaseNotesUrl(string baseUrl, CultureInfo culture) =>
        CreateDocumentUrl(baseUrl, culture, RELEASE_NOTES_JA_FILE_NAME, RELEASE_NOTES_EN_FILE_NAME);

    /// <summary>
    /// 表示言語に合わせて、開発者のほかのアプリを紹介するページの URL を作成します。
    /// 紹介のページは日本語だけのため、日本語以外の言語の場合は、Microsoft Store の発行元のアプリの一覧を返します。
    /// </summary>
    /// <param name="japaneseUrl">アプリを紹介する日本語のページの URL。</param>
    /// <param name="publisherName">Microsoft Store の発行元の表示名。</param>
    /// <param name="culture">表示言語。</param>
    /// <returns>ほかのアプリを紹介するページの URL。</returns>
    public static string CreateMoreAppsUrl(string japaneseUrl, string publisherName, CultureInfo culture)
    {
        // ストアのページの言語と地域は指定しない。指定しなければ、ブラウザーの言語と利用者の地域で表示される
        return IsJapanese(culture)
            ? japaneseUrl
            : $"https://apps.microsoft.com/search/publisher?name={Uri.EscapeDataString(publisherName)}";
    }

    /// <summary>
    /// Microsoft Store の、アプリの評価とレビューを書く画面の URL を作成します。
    /// </summary>
    /// <param name="storeId">アプリのストア ID（12 文字）。</param>
    /// <returns>Microsoft Store アプリで開く URL。</returns>
    public static string CreateStoreReviewUrl(string storeId) =>
        $"ms-windows-store://review/?ProductId={Uri.EscapeDataString(storeId)}";

    /// <summary>
    /// バージョンを表示用の文字列にします。
    /// ストアに出すパッケージは 4 つ目の数字（リビジョン）が 0 のため、0 の場合は省きます。
    /// </summary>
    /// <param name="version">表示するバージョン。</param>
    /// <returns>「1.0.0」や「1.0.0.1」の形のバージョン。</returns>
    public static string FormatVersion(Version version)
    {
        var build = Math.Max(version.Build, 0);
        return version.Revision > 0
            ? $"{version.Major}.{version.Minor}.{build}.{version.Revision}"
            : $"{version.Major}.{version.Minor}.{build}";
    }

    /// <summary>
    /// 「このアプリについて」の本文を作成します。
    /// </summary>
    /// <param name="productName">アプリ名。</param>
    /// <param name="version">アプリのバージョン。</param>
    /// <param name="copyright">著作権表記。無い場合は null。</param>
    /// <returns>アプリ名・バージョン・著作権表記を含む本文。</returns>
    public static string CreateMessage(
        string productName,
        Version version,
        string? copyright)
    {
        // 表示言語に合わせて「バージョン 1.0.0」か「Version 1.0.0」にする
        var message = $"{productName}\n{string.Format(Strings.AboutVersion, FormatVersion(version))}";
        return string.IsNullOrWhiteSpace(copyright)
            ? message
            : $"{message}\n\n{copyright}";
    }

    /// <summary>
    /// 表示言語に合わせて、日本語版か英語版の文書の URL を作成します。
    /// </summary>
    /// <param name="baseUrl">文書のあるフォルダーの URL。</param>
    /// <param name="culture">表示言語。</param>
    /// <param name="japaneseFileName">日本語版のファイル名。</param>
    /// <param name="englishFileName">英語版のファイル名。</param>
    /// <returns>文書の URL。</returns>
    private static string CreateDocumentUrl(
        string baseUrl,
        CultureInfo culture,
        string japaneseFileName,
        string englishFileName) =>
        $"{baseUrl.TrimEnd('/')}/{(IsJapanese(culture) ? japaneseFileName : englishFileName)}";

    /// <summary>表示言語が日本語かどうかを取得します。</summary>
    /// <param name="culture">表示言語。</param>
    /// <returns>日本語なら true。</returns>
    private static bool IsJapanese(CultureInfo culture) => culture.TwoLetterISOLanguageName == "ja";
}
