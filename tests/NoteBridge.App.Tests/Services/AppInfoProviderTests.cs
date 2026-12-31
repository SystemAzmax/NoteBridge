using System.Globalization;
using System.Reflection;
using NoteBridge.App.Services;
using NoteBridge.Core.Services;

namespace NoteBridge.App.Tests.Services;

/// <summary>
/// <see cref="AppInfoProvider"/> のテスト。
/// テストはパッケージなしで実行されます。
/// </summary>
public class AppInfoProviderTests
{
    /// <summary>
    /// パッケージなしで実行した場合は、例外にならず、
    /// アセンブリのバージョンを返すことを検証します。
    /// </summary>
    [Fact]
    public void GetVersion_パッケージなしで実行した場合_アセンブリのバージョンを返す()
    {
        // Act
        var version = AppInfoProvider.GetVersion();

        // Assert
        Assert.Equal(typeof(AppInfoProvider).Assembly.GetName().Version, version);
    }

    /// <summary>
    /// 本文に、表示言語に合ったアプリ名とバージョン、アプリの csproj で設定した著作権表記が入ることを検証します。
    /// </summary>
    /// <param name="cultureName">表示言語。</param>
    /// <param name="expectedName">期待するアプリ名。</param>
    /// <param name="expectedVersionLabel">期待するバージョンの見出し。</param>
    [Theory]
    [InlineData("ja-JP", "メモブリッジ", "バージョン ")]
    [InlineData("en-US", "NoteBridge", "Version ")]
    public void CreateAboutMessage_パッケージなしで実行した場合_アプリ名とバージョンと著作権表記を含む(
        string cultureName,
        string expectedName,
        string expectedVersionLabel)
    {
        // Arrange
        var copyright = typeof(AppInfoProvider).Assembly
            .GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright;
        var originalCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo(cultureName);

        try
        {
            // Act
            var message = AppInfoProvider.CreateAboutMessage();

            // Assert
            Assert.False(string.IsNullOrWhiteSpace(copyright));
            var version = AppAboutInfo.FormatVersion(AppInfoProvider.GetVersion());
            Assert.Equal($"{expectedName}\n{expectedVersionLabel}{version}\n\n{copyright}", message);
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    /// <summary>
    /// ライセンス表示のファイルが、アプリと同じフォルダーに出力されていることを検証します。
    /// </summary>
    [Fact]
    public void ThirdPartyNoticesPath_ビルド出力_ライセンス表示のファイルがある()
    {
        // Act
        var path = AppInfoProvider.ThirdPartyNoticesPath;

        // Assert
        Assert.True(File.Exists(path), $"ファイルがありません: {path}");
        Assert.Contains(
            "メモブリッジ サードパーティ ソフトウェアのライセンス情報",
            File.ReadAllText(path));
    }

    /// <summary>
    /// 使い方ガイドの URL が、このアプリのリポジトリの docs フォルダーのガイドを指すことを検証します。
    /// 日本語版と英語版のどちらになるかは、テストを実行する PC の表示言語によります。
    /// </summary>
    [Fact]
    public void UserGuideUrl_リポジトリのdocsフォルダー_使い方ガイドを指す()
    {
        // Act
        var url = AppInfoProvider.UserGuideUrl;

        // Assert
        Assert.StartsWith("https://github.com/SystemAzmax/NoteBridge/blob/", url);
        Assert.Matches(@"/docs/UserGuide(_ja)?\.md$", url);
    }

    /// <summary>
    /// リリースノートの URL が、このアプリのリポジトリの既定のブランチ (master) の docs フォルダーにある、
    /// 表示言語に合ったファイルを指すことを検証します。
    /// </summary>
    /// <param name="cultureName">表示言語。</param>
    /// <param name="expected">期待する URL。</param>
    [Theory]
    [InlineData("ja-JP", "https://github.com/SystemAzmax/NoteBridge/blob/master/docs/ReleaseNotes_ja.md")]
    [InlineData("en-US", "https://github.com/SystemAzmax/NoteBridge/blob/master/docs/ReleaseNotes.md")]
    public void ReleaseNotesUrl_表示言語_日本語なら日本語版でそれ以外は英語版を指す(
        string cultureName,
        string expected)
    {
        // Arrange
        var originalCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo(cultureName);

        try
        {
            // Act
            var url = AppInfoProvider.ReleaseNotesUrl;

            // Assert
            Assert.Equal(expected, url);
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    /// <summary>
    /// ほかのアプリの URL が、日本語なら開発者のサイト、それ以外ならストアの発行元の一覧になることを検証します。
    /// </summary>
    /// <param name="cultureName">表示言語。</param>
    /// <param name="expected">期待する URL。</param>
    [Theory]
    [InlineData("ja-JP", "https://systemazmax.com/apps/")]
    [InlineData("en-US", "https://apps.microsoft.com/search/publisher?name=%E3%81%82%E3%81%9A%E3%81%BE%E5%B1%8B")]
    public void MoreAppsUrl_表示言語_日本語なら開発者のサイトでそれ以外はストアの一覧を指す(
        string cultureName,
        string expected)
    {
        // Arrange
        var originalCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo(cultureName);

        try
        {
            // Act
            var url = AppInfoProvider.MoreAppsUrl;

            // Assert
            Assert.Equal(expected, url);
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    /// <summary>
    /// 評価の画面の URL が、このアプリのストア ID を指すことを検証します。
    /// ストア ID の形（大文字の英数字 12 文字）も確かめます。
    /// </summary>
    [Fact]
    public void StoreReviewUrl_ストアID_このアプリの評価の画面を指す()
    {
        // Act
        var url = AppInfoProvider.StoreReviewUrl;

        // Assert
        Assert.EndsWith("?ProductId=9P35M7CMFSW9", url);
        Assert.Matches(@"^ms-windows-store://review/\?ProductId=[0-9A-Z]{12}$", url);
    }
}
