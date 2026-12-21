using System.Globalization;
using NoteBridge.Core.Resources;

namespace NoteBridge.Core.Services;

/// <summary>
/// 画面の言語 (設定の Language) を、表示に使うカルチャー (<see cref="CultureInfo.CurrentUICulture"/>) に当てはめる。
/// 文字列は Resources\Strings.resx (英語) と Strings.ja.resx (日本語) にあり、日本語以外の言語では英語になる。
/// </summary>
public static class AppLanguage
{
    /// <summary>Windows の表示言語に従う (既定)</summary>
    public const string AUTO = "auto";

    /// <summary>日本語</summary>
    public const string JAPANESE = "ja";

    /// <summary>英語</summary>
    public const string ENGLISH = "en";

    /// <summary>設定に書ける値</summary>
    public static IReadOnlyList<string> Values { get; } = [AUTO, JAPANESE, ENGLISH];

    /// <summary>
    /// 起動したときの表示言語 (Windows の表示言語)。
    /// <see cref="Apply"/> で表示言語を変えたあとに「自動」へ戻すため、最初に使われたときの値を覚えておく。
    /// </summary>
    private static readonly CultureInfo SystemUICulture = CultureInfo.CurrentUICulture;

    /// <summary>
    /// 設定の値を、<see cref="AppAppearance"/> の言語タグ (ja-JP / en-US) にする。
    /// 自動と知らない値は null (Windows の設定に合わせる)
    /// </summary>
    public static string? ToLanguageTag(string? language) => language?.Trim().ToLowerInvariant() switch
    {
        JAPANESE => AppAppearance.JAPANESE,
        ENGLISH => AppAppearance.ENGLISH,
        _ => null,
    };

    /// <summary>
    /// <see cref="AppAppearance"/> の言語タグを、設定の値 (ja / en / auto) にする。
    /// 設定ファイルの値は、前の版と同じ書き方のままにする
    /// </summary>
    public static string FromLanguageTag(string? languageTag) => AppAppearance.NormalizeLanguage(languageTag) switch
    {
        AppAppearance.JAPANESE => JAPANESE,
        AppAppearance.ENGLISH => ENGLISH,
        _ => AUTO,
    };

    /// <summary>設定に書ける値か (大文字・小文字は区別しない)</summary>
    public static bool IsValid(string? language) =>
        language is not null && Values.Contains(language.Trim().ToLowerInvariant());

    /// <summary>設定の値から、表示に使うカルチャーを決める。知らない値は「自動」として扱う</summary>
    public static CultureInfo Resolve(string? language) => language?.Trim().ToLowerInvariant() switch
    {
        JAPANESE => CultureInfo.GetCultureInfo("ja-JP"),
        ENGLISH => CultureInfo.GetCultureInfo("en-US"),
        _ => SystemUICulture,
    };

    /// <summary>
    /// 表示言語を切り替える。Core の文字列とアプリ名は、このあとどのスレッドや非同期の処理から取り出しても、この言語になる。
    /// 数字や日付の書き方 (<see cref="CultureInfo.CurrentCulture"/>) は変えない。
    /// </summary>
    /// <remarks>
    /// <see cref="CultureInfo.CurrentUICulture"/> は非同期の処理の中で変えると、その処理を抜けたときに元に戻る。
    /// そのため、文字列の取り出しに使う言語は <see cref="Strings.Culture"/> (どこからでも同じ値) に設定する。
    /// アプリの resx の Strings にも、戻り値を設定すること。
    /// </remarks>
    /// <returns>表示に使うカルチャー。</returns>
    public static CultureInfo Apply(string? language)
    {
        var culture = Resolve(language);
        Strings.Culture = culture;
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        return culture;
    }
}
