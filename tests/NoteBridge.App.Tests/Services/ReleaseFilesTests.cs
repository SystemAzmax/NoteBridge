using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NoteBridge.App.Services;

namespace NoteBridge.App.Tests.Services;

/// <summary>
/// リリースのときにそろえておくファイル (マニフェスト、csproj、リリースノート) のテスト。
/// ビルドの出力には入らないので、リポジトリのファイルを直接読みます。
/// </summary>
public partial class ReleaseFilesTests
{
    /// <summary>
    /// 「ほかのアプリ」で開くストアの一覧の発行元が、マニフェストの PublisherDisplayName と同じであることを検証します。
    /// 違っていると、一覧が空になります。
    /// </summary>
    [Fact]
    public void ストアの一覧の発行元_マニフェストのPublisherDisplayNameと同じ()
    {
        // Arrange
        var manifest = XDocument.Load(RepositoryFile("src", "NoteBridge.Package", "Package.appxmanifest"));
        var expected = manifest.Descendants().Single(e => e.Name.LocalName == "PublisherDisplayName").Value;
        var originalCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo("en-US");

        try
        {
            // Act
            var url = AppInfoProvider.MoreAppsUrl;

            // Assert
            Assert.EndsWith("?name=" + Uri.EscapeDataString(expected), url);
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    /// <summary>
    /// マニフェストと csproj のバージョンが同じで、リリースノートの一番上がそのバージョンであることを検証します。
    /// </summary>
    [Fact]
    public void バージョン_マニフェストとcsprojとリリースノートでそろっている()
    {
        // Arrange
        var manifest = XDocument.Load(RepositoryFile("src", "NoteBridge.Package", "Package.appxmanifest"));
        var project = XDocument.Load(RepositoryFile("src", "NoteBridge.App", "NoteBridge.App.csproj"));

        // Act
        var packageVersion = manifest.Descendants().Single(e => e.Name.LocalName == "Identity").Attribute("Version")!.Value;
        var projectVersion = project.Descendants("Version").Single().Value;

        // Assert
        Assert.Equal(projectVersion + ".0", packageVersion);
        Assert.Equal(projectVersion, ReleaseVersions("ReleaseNotes_ja.md")[0]);
    }

    /// <summary>
    /// リリースノートの日本語版と英語版で、バージョンの見出しと、バージョンごとの項目の数がそろっていることを検証します。
    /// </summary>
    [Fact]
    public void リリースノート_日本語版と英語版で見出しと項目の数がそろっている()
    {
        // Assert
        Assert.NotEmpty(ReleaseVersions("ReleaseNotes.md"));
        Assert.Equal(ReleaseVersions("ReleaseNotes.md"), ReleaseVersions("ReleaseNotes_ja.md"));
        Assert.Equal(ItemCounts("ReleaseNotes.md"), ItemCounts("ReleaseNotes_ja.md"));
    }

    /// <summary>
    /// リリースノートの一番上の節の本文が、ストアの「このバージョンの新機能」の上限 (1,500 文字) に収まることを検証します。
    /// 貼り付けるのはコードブロックの中だけなので、節の全体が 1 つのコードブロックであることを確かめて、その中を数えます。
    /// 貼り付けると改行が 2 文字になることがあるので、改行は 2 文字と数えます。
    /// </summary>
    /// <param name="fileName">リリースノートのファイル名。</param>
    [Theory]
    [InlineData("ReleaseNotes.md")]
    [InlineData("ReleaseNotes_ja.md")]
    public void リリースノート_最新のバージョンの節はストアの上限に収まる(string fileName)
    {
        // Act
        // 0 番目は見出しの前、1 番目は最新のバージョンの番号、2 番目がその節
        var latest = VersionHeading().Split(ReadDocument(fileName))[2].Trim();

        var body = CodeBlock().Match(latest);

        // Assert
        Assert.True(body.Success, "節の全体が、1 つのコードブロック (```text) になっていません。");
        Assert.InRange(body.Groups[1].Value.Replace("\n", "\r\n", StringComparison.Ordinal).Length, 1, 1500);
    }

    private static string[] ReleaseVersions(string fileName) =>
        VersionHeading().Matches(ReadDocument(fileName)).Select(match => match.Groups[1].Value).ToArray();

    private static int[] ItemCounts(string fileName) =>
        VersionHeading().Split(ReadDocument(fileName)).Select(section => section.Split('\n').Count(line => line.StartsWith("- ", StringComparison.Ordinal))).ToArray();

    private static string ReadDocument(string fileName) =>
        File.ReadAllText(RepositoryFile("docs", fileName)).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>
    /// テストの出力フォルダーから上にたどって、リポジトリのファイルのパスを返します。
    /// </summary>
    /// <param name="parts">リポジトリのフォルダーからの相対パス。</param>
    /// <returns>ファイルのパス。</returns>
    private static string RepositoryFile(params string[] parts)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "NoteBridge.slnx")))
        {
            folder = folder.Parent;
        }
        Assert.NotNull(folder);
        return Path.Combine([folder!.FullName, .. parts]);
    }

    [GeneratedRegex(@"^## (\d+\.\d+\.\d+)$", RegexOptions.Multiline)]
    private static partial Regex VersionHeading();

    // 中に別のコードブロックの区切りがあるもの (節が 2 つ以上に分かれている) は当てはめない
    [GeneratedRegex(@"\A```text\n((?:(?!```).)+)\n```\z", RegexOptions.Singleline)]
    private static partial Regex CodeBlock();
}
