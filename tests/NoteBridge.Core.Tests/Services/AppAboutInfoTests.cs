using System.Globalization;
using NoteBridge.Core.Services;

namespace NoteBridge.Core.Tests.Services;

/// <summary>
/// <see cref="AppAboutInfo"/> のテスト。
/// 「このアプリについて」に表示するバージョンと本文、「アプリの情報」のボタンが開くページの URL を検証します。
/// </summary>
public class AppAboutInfoTests
{
    /// <summary>
    /// バージョンの 4 つ目の数字が 0 の場合は省き、0 以外の場合は表示することを検証します。
    /// </summary>
    /// <param name="version">表示するバージョン。</param>
    /// <param name="expected">期待する表示。</param>
    [Theory]
    [InlineData("1.0.0.0", "1.0.0")]
    [InlineData("1.2.3.0", "1.2.3")]
    [InlineData("1.2.3.4", "1.2.3.4")]
    [InlineData("1.2", "1.2.0")]
    public void FormatVersion_バージョン_リビジョンが0なら省いて表示する(
        string version,
        string expected)
    {
        // Act
        var text = AppAboutInfo.FormatVersion(Version.Parse(version));

        // Assert
        Assert.Equal(expected, text);
    }

    /// <summary>
    /// 本文に、アプリ名・バージョン・著作権表記が入ることを検証します。
    /// </summary>
    [Fact]
    public void CreateMessage_著作権表記がある場合_バージョンと著作権表記を含む()
    {
        // Act
        var message = AppAboutInfo.CreateMessage(
            "AppRoulette",
            new Version(1, 2, 3, 0),
            copyright: "© 2026 azmax");

        // Assert
        Assert.Equal("AppRoulette\nバージョン 1.2.3\n\n© 2026 azmax", message);
    }

    /// <summary>
    /// 著作権表記が無い場合は、著作権表記の行を出さないことを検証します。
    /// </summary>
    [Fact]
    public void CreateMessage_著作権表記が無い場合_著作権表記の行を出さない()
    {
        // Act
        var message = AppAboutInfo.CreateMessage(
            "AppRoulette",
            new Version(1, 0, 0, 0),
            copyright: null);

        // Assert
        Assert.Equal("AppRoulette\nバージョン 1.0.0", message);
    }

    /// <summary>
    /// 表示言語が英語の場合は、バージョンを英語で表示することを検証します。
    /// </summary>
    [Fact]
    public void CreateMessage_表示言語が英語の場合_英語で表示する()
    {
        // Arrange
        using var _ = TestCulture.Use("en-US");

        // Act
        var message = AppAboutInfo.CreateMessage("NoteBridge", new Version(1, 2, 3, 0), copyright: "© 2026 SystemAzmax");

        // Assert
        Assert.Equal("NoteBridge\nVersion 1.2.3\n\n© 2026 SystemAzmax", message);
    }

    /// <summary>
    /// 表示言語が日本語なら日本語版、それ以外なら英語版の使い方ガイドの URL になることを検証します。
    /// フォルダーの URL の最後に「/」があっても、重ねないことも検証します。
    /// </summary>
    /// <param name="baseUrl">ガイドのあるフォルダーの URL。</param>
    /// <param name="cultureName">表示言語。</param>
    /// <param name="expected">期待する URL。</param>
    [Theory]
    [InlineData("https://example.com/docs", "ja-JP", "https://example.com/docs/UserGuide_ja.md")]
    [InlineData("https://example.com/docs/", "ja", "https://example.com/docs/UserGuide_ja.md")]
    [InlineData("https://example.com/docs", "en-US", "https://example.com/docs/UserGuide.md")]
    [InlineData("https://example.com/docs", "fr-FR", "https://example.com/docs/UserGuide.md")]
    public void CreateUserGuideUrl_表示言語_日本語なら日本語版でそれ以外は英語版を返す(
        string baseUrl,
        string cultureName,
        string expected)
    {
        // Act
        var url = AppAboutInfo.CreateUserGuideUrl(baseUrl, CultureInfo.GetCultureInfo(cultureName));

        // Assert
        Assert.Equal(expected, url);
    }

    /// <summary>
    /// 表示言語が日本語なら日本語版、それ以外なら英語版のリリースノートの URL になることを検証します。
    /// </summary>
    /// <param name="baseUrl">リリースノートのあるフォルダーの URL。</param>
    /// <param name="cultureName">表示言語。</param>
    /// <param name="expected">期待する URL。</param>
    [Theory]
    [InlineData("https://example.com/docs", "ja-JP", "https://example.com/docs/ReleaseNotes_ja.md")]
    [InlineData("https://example.com/docs/", "ja", "https://example.com/docs/ReleaseNotes_ja.md")]
    [InlineData("https://example.com/docs", "en-US", "https://example.com/docs/ReleaseNotes.md")]
    [InlineData("https://example.com/docs", "fr-FR", "https://example.com/docs/ReleaseNotes.md")]
    public void CreateReleaseNotesUrl_表示言語_日本語なら日本語版でそれ以外は英語版を返す(
        string baseUrl,
        string cultureName,
        string expected)
    {
        // Act
        var url = AppAboutInfo.CreateReleaseNotesUrl(baseUrl, CultureInfo.GetCultureInfo(cultureName));

        // Assert
        Assert.Equal(expected, url);
    }

    /// <summary>
    /// 表示言語が日本語なら紹介のページ、それ以外なら Microsoft Store の発行元の一覧の URL になることを検証します。
    /// 発行元の名前の日本語は、URL に使える形に直します。
    /// </summary>
    /// <param name="cultureName">表示言語。</param>
    /// <param name="expected">期待する URL。</param>
    [Theory]
    [InlineData("ja-JP", "https://example.com/apps/")]
    [InlineData("en-US", "https://apps.microsoft.com/search/publisher?name=%E3%81%82%E3%81%9A%E3%81%BE%E5%B1%8B")]
    [InlineData("fr-FR", "https://apps.microsoft.com/search/publisher?name=%E3%81%82%E3%81%9A%E3%81%BE%E5%B1%8B")]
    public void CreateMoreAppsUrl_表示言語_日本語なら紹介のページでそれ以外はストアの一覧を返す(
        string cultureName,
        string expected)
    {
        // Act
        var url = AppAboutInfo.CreateMoreAppsUrl(
            "https://example.com/apps/",
            "あずま屋",
            CultureInfo.GetCultureInfo(cultureName));

        // Assert
        Assert.Equal(expected, url);
    }

    /// <summary>
    /// ストア ID から、評価とレビューの画面の URL を作ることを検証します。
    /// </summary>
    [Fact]
    public void CreateStoreReviewUrl_ストアID_評価とレビューの画面のURLを返す()
    {
        // Act
        var url = AppAboutInfo.CreateStoreReviewUrl("9PNK3KC7PLXK");

        // Assert
        Assert.Equal("ms-windows-store://review/?ProductId=9PNK3KC7PLXK", url);
    }
}
