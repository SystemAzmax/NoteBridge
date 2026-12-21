using System.Globalization;
using NoteBridge.Core.Services;

namespace NoteBridge.Core.Tests.Services;

/// <summary>
/// <see cref="AppAppearance"/> のテスト。
/// テーマと保存する文字の行き来、選べる言語、画面の文字に使う言語の決め方を検証します。
/// </summary>
public class AppAppearanceTests
{
    /// <summary>
    /// テーマを保存する文字にして、読み戻すと同じテーマになることを検証します。
    /// </summary>
    /// <param name="theme">テーマ。</param>
    [Theory]
    [InlineData(AppTheme.System)]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.Dark)]
    public void ThemeToSettingValue_読み戻すと同じテーマになる(AppTheme theme)
    {
        // Act
        var value = AppAppearance.ThemeToSettingValue(theme);

        // Assert
        Assert.Equal(theme, AppAppearance.ThemeFromSettingValue(value));
    }

    /// <summary>
    /// 無い・空・知らない値は、Windows に合わせるテーマとして読むことを検証します。
    /// </summary>
    /// <param name="value">保存した文字。</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("blue")]
    public void ThemeFromSettingValue_知らない値はWindowsに合わせる(string? value)
    {
        Assert.Equal(
            AppTheme.System,
            AppAppearance.ThemeFromSettingValue(value));
    }

    /// <summary>
    /// 大文字・小文字や前後の空白が違っても、テーマとして読むことを検証します。
    /// </summary>
    [Fact]
    public void ThemeFromSettingValue_大文字や空白があっても読む()
    {
        Assert.Equal(
            AppTheme.Dark,
            AppAppearance.ThemeFromSettingValue(" DARK "));
    }

    /// <summary>
    /// 選べる言語は言語タグにそろえ、それ以外は Windows に合わせる（null）に
    /// することを検証します。
    /// </summary>
    /// <param name="language">言語タグ。</param>
    /// <param name="expected">期待する値。</param>
    [Theory]
    [InlineData("ja-JP", "ja-JP")]
    [InlineData("JA-jp", "ja-JP")]
    [InlineData("en-us", "en-US")]
    [InlineData("fr-FR", null)]
    [InlineData("ja", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void NormalizeLanguage_選べる言語だけを返す(
        string? language,
        string? expected)
    {
        Assert.Equal(expected, AppAppearance.NormalizeLanguage(language));
    }

    /// <summary>
    /// 言語と選択肢の位置を行き来できることを検証します。
    /// </summary>
    /// <param name="language">言語タグ。</param>
    /// <param name="index">選択肢の位置。</param>
    [Theory]
    [InlineData(null, 0)]
    [InlineData("ja-JP", 1)]
    [InlineData("en-US", 2)]
    public void LanguageIndex_言語と位置を行き来できる(
        string? language,
        int index)
    {
        Assert.Equal(index, AppAppearance.LanguageIndex(language));
        Assert.Equal(language, AppAppearance.LanguageAt(index));
    }

    /// <summary>
    /// 選べない言語は先頭（Windows に合わせる）、範囲の外の位置は null に
    /// することを検証します。
    /// </summary>
    [Fact]
    public void LanguageIndex_選べない値は_Windowsに合わせる()
    {
        var count = AppAppearance.LanguageChoices.Count;

        Assert.Equal(0, AppAppearance.LanguageIndex("fr-FR"));
        Assert.Null(AppAppearance.LanguageAt(-1));
        Assert.Null(AppAppearance.LanguageAt(count));
    }

    /// <summary>
    /// 選んだ言語があれば、Windows の表示言語によらずその言語を使うことを検証します。
    /// </summary>
    /// <param name="chosen">選んだ言語。</param>
    /// <param name="windows">Windows の表示言語。</param>
    [Theory]
    [InlineData("en-US", "ja-JP")]
    [InlineData("ja-JP", "en-US")]
    [InlineData("ja-JP", "fr-FR")]
    public void ResourceLanguage_選んだ言語を使う(string chosen, string windows)
    {
        Assert.Equal(
            chosen,
            AppAppearance.ResourceLanguage(chosen, new CultureInfo(windows)));
    }

    /// <summary>
    /// Windows に合わせるときは、日本語の Windows なら日本語、
    /// それ以外は英語を使うことを検証します。
    /// </summary>
    /// <param name="windows">Windows の表示言語。</param>
    /// <param name="expected">期待する言語。</param>
    [Theory]
    [InlineData("ja-JP", "ja-JP")]
    [InlineData("ja", "ja-JP")]
    [InlineData("en-GB", "en-US")]
    [InlineData("fr-FR", "en-US")]
    public void ResourceLanguage_Windowsに合わせるときは日本語か英語(
        string windows,
        string expected)
    {
        Assert.Equal(
            expected,
            AppAppearance.ResourceLanguage(null, new CultureInfo(windows)));
    }
}
