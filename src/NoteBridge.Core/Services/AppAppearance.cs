using System.Globalization;

namespace NoteBridge.Core.Services;

/// <summary>
/// 画面のテーマ（外観）。
/// </summary>
public enum AppTheme
{
    /// <summary>Windows の設定（アプリ モード）に合わせる（既定）。</summary>
    System = 0,

    /// <summary>ライト。</summary>
    Light = 1,

    /// <summary>ダーク。</summary>
    Dark = 2,
}

/// <summary>
/// 外観（テーマ）と表示の言語の値を扱います。UI に依存しません。
/// </summary>
/// <remarks>
/// 設定に保存する文字と <see cref="AppTheme"/> の行き来、選べる言語、
/// 画面の文字に使う言語の決め方をまとめます。
/// 表示の言語は、アプリが持っている言語（日本語と英語）だけを選べます。
/// </remarks>
public static class AppAppearance
{
    /// <summary>設定に保存する、ライトの値。</summary>
    public const string THEME_LIGHT_VALUE = "light";

    /// <summary>設定に保存する、ダークの値。</summary>
    public const string THEME_DARK_VALUE = "dark";

    /// <summary>日本語の言語タグ。</summary>
    public const string JAPANESE = "ja-JP";

    /// <summary>英語の言語タグ。</summary>
    public const string ENGLISH = "en-US";

    /// <summary>
    /// 選択肢に出す日本語の名前。どちらの言語の画面でも、この名前で出します。
    /// </summary>
    public const string JAPANESE_NAME = "日本語";

    /// <summary>
    /// 選択肢に出す英語の名前。どちらの言語の画面でも、この名前で出します。
    /// </summary>
    public const string ENGLISH_NAME = "English";

    /// <summary>日本語の言語コード（2 文字）。</summary>
    private const string JAPANESE_LANGUAGE_CODE = "ja";

    /// <summary>
    /// 選べる言語（選択肢の並び順）。<c>null</c> は Windows の設定に合わせます。
    /// </summary>
    public static IReadOnlyList<string?> LanguageChoices { get; } =
        [null, JAPANESE, ENGLISH];

    /// <summary>
    /// テーマを、設定に保存する文字にします。
    /// </summary>
    /// <param name="theme">テーマ。</param>
    /// <returns>保存する文字。Windows に合わせるときは <c>null</c>（保存しない）。</returns>
    public static string? ThemeToSettingValue(AppTheme theme) => theme switch
    {
        AppTheme.Light => THEME_LIGHT_VALUE,
        AppTheme.Dark => THEME_DARK_VALUE,
        _ => null,
    };

    /// <summary>
    /// 設定に保存した文字を、テーマにします。
    /// </summary>
    /// <param name="value">保存した文字。</param>
    /// <returns>テーマ。無い・知らない値なら <see cref="AppTheme.System"/>。</returns>
    public static AppTheme ThemeFromSettingValue(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            THEME_LIGHT_VALUE => AppTheme.Light,
            THEME_DARK_VALUE => AppTheme.Dark,
            _ => AppTheme.System,
        };

    /// <summary>
    /// 選べる言語なら、その言語タグにそろえます。
    /// </summary>
    /// <param name="language">言語タグ（大文字・小文字は問わない）。</param>
    /// <returns>
    /// 選べる言語ならその言語タグ。それ以外（<c>null</c> を含む）は
    /// <c>null</c>（Windows の設定に合わせる）。
    /// </returns>
    public static string? NormalizeLanguage(string? language) =>
        LanguageChoices.FirstOrDefault(choice =>
            choice is not null
            && string.Equals(
                choice,
                language?.Trim(),
                StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 言語の選択肢での位置を返します（ComboBox の SelectedIndex 用）。
    /// </summary>
    /// <param name="language">言語タグ。Windows に合わせるときは <c>null</c>。</param>
    /// <returns>位置。選べない言語は Windows に合わせる（0）とみなします。</returns>
    public static int LanguageIndex(string? language) =>
        Math.Max(0, IndexOfChoice(NormalizeLanguage(language)));

    /// <summary>
    /// 言語の選択肢の位置から、言語タグを返します。
    /// </summary>
    /// <param name="index">位置（ComboBox の SelectedIndex）。</param>
    /// <returns>言語タグ。範囲の外と Windows に合わせるときは <c>null</c>。</returns>
    public static string? LanguageAt(int index) =>
        index >= 0 && index < LanguageChoices.Count
            ? LanguageChoices[index]
            : null;

    /// <summary>
    /// 画面の文字に使う言語を決めます。
    /// </summary>
    /// <param name="chosen">選んだ言語。Windows に合わせるときは <c>null</c>。</param>
    /// <param name="windowsCulture">Windows の表示言語。</param>
    /// <returns>
    /// 選んだ言語があればその言語。無ければ、Windows の表示言語が日本語なら日本語、
    /// それ以外は英語。
    /// </returns>
    public static string ResourceLanguage(
        string? chosen,
        CultureInfo windowsCulture) =>
        NormalizeLanguage(chosen)
            ?? (windowsCulture.TwoLetterISOLanguageName
                == JAPANESE_LANGUAGE_CODE
                ? JAPANESE
                : ENGLISH);

    /// <summary>
    /// 選択肢の中の位置を探します。
    /// </summary>
    /// <param name="language">言語タグ（そろえたもの）。</param>
    /// <returns>位置。無ければ -1。</returns>
    private static int IndexOfChoice(string? language)
    {
        for (var i = 0; i < LanguageChoices.Count; i++)
        {
            if (LanguageChoices[i] == language)
            {
                return i;
            }
        }

        return -1;
    }
}

/// <summary>
/// 外観（テーマ）と表示の言語の保存先です。
/// アプリの設定の保存先（データベースや settings.json）で実装します。
/// </summary>
/// <remarks>
/// どちらも、その PC だけの設定です。端末の間で同期するアプリでも、同期しません。
/// </remarks>
public interface IAppearanceSettingsStore
{
    /// <summary>
    /// テーマを非同期で取得します。
    /// </summary>
    /// <returns>テーマ。保存していない場合は <see cref="AppTheme.System"/>。</returns>
    Task<AppTheme> GetThemeAsync();

    /// <summary>
    /// テーマを非同期で保存します。
    /// </summary>
    /// <param name="theme">テーマ。</param>
    Task SaveThemeAsync(AppTheme theme);

    /// <summary>
    /// 表示の言語を非同期で取得します。
    /// </summary>
    /// <returns>
    /// 言語タグ（<see cref="AppAppearance.LanguageChoices"/> のどれか）。
    /// Windows に合わせる場合と、保存していない場合は <c>null</c>。
    /// </returns>
    Task<string?> GetDisplayLanguageAsync();

    /// <summary>
    /// 表示の言語を非同期で保存します。
    /// </summary>
    /// <param name="language">言語タグ。Windows に合わせる場合は <c>null</c>。</param>
    Task SaveDisplayLanguageAsync(string? language);
}
