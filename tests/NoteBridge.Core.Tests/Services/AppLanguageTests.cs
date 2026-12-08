using System.Collections;
using System.Globalization;
using System.Text.RegularExpressions;
using NoteBridge.Core.Resources;
using NoteBridge.Core.Services;

namespace NoteBridge.Core.Tests.Services;

/// <summary>
/// <see cref="AppLanguage"/> と、Core の文字列 (Resources\Strings.resx と Strings.ja.resx) のテスト。
/// </summary>
public partial class AppLanguageTests
{
    [Theory]
    [InlineData("ja", "ja-JP")]
    [InlineData("JA", "ja-JP")]
    [InlineData("en", "en-US")]
    [InlineData(" en ", "en-US")]
    public void 日本語か英語を選ぶと_そのカルチャーになる(string language, string expected)
    {
        AppLanguage.Resolve(language).Name.Should().Be(expected);
    }

    [Theory]
    [InlineData("auto")]
    [InlineData("fr")]
    [InlineData("")]
    [InlineData(null)]
    public void 自動か知らない値なら_起動したときの表示言語になる(string? language)
    {
        // 起動したときの表示言語は、PC によって違うため、「自動」と同じになることだけを確かめる
        AppLanguage.Resolve(language).Should().BeSameAs(AppLanguage.Resolve(AppLanguage.AUTO));
    }

    [Theory]
    [InlineData("auto", true)]
    [InlineData("ja", true)]
    [InlineData("En", true)]
    [InlineData("fr", false)]
    [InlineData(null, false)]
    public void 設定に書ける値かを見分ける(string? language, bool expected)
    {
        AppLanguage.IsValid(language).Should().Be(expected);
    }

    [Fact]
    public void 設定の言語の既定値は自動()
    {
        new NoteBridgeSettings().Language.Should().Be(AppLanguage.AUTO);
    }

    [Fact]
    public void 表示言語に合わせて文字列を取り出す()
    {
        using (TestCulture.Use("ja-JP"))
        {
            Strings.SyncActionError.Should().Be("失敗");
        }
        using (TestCulture.Use("en-US"))
        {
            Strings.SyncActionError.Should().Be("Failed");
        }
        using (TestCulture.Use("de-DE"))
        {
            Strings.SyncActionError.Should().Be("Failed", "日本語以外の言語では英語にする");
        }
    }

    [Fact]
    public void 英語と日本語の文字列は_同じキーと同じ埋め込み位置を持つ()
    {
        var english = Read(CultureInfo.InvariantCulture);
        var japanese = Read(CultureInfo.GetCultureInfo("ja"));

        japanese.Keys.Should().BeEquivalentTo(english.Keys);
        foreach (var (key, value) in english)
        {
            Placeholders(japanese[key]).Should().BeEquivalentTo(Placeholders(value), $"{key} の {{0}} などがそろっていない");
        }
    }

    private static Dictionary<string, string> Read(CultureInfo culture)
    {
        var set = Strings.ResourceManager.GetResourceSet(culture, createIfNotExists: true, tryParents: false)!;
        return set.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value!);
    }

    private static HashSet<string> Placeholders(string value) =>
        PlaceholderPattern().Matches(value).Select(m => m.Value).ToHashSet();

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex PlaceholderPattern();
}
