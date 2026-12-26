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
}
