using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using NoteBridge.App.Services;

namespace NoteBridge.App.Tests.Resources;

/// <summary>
/// アプリの画面の文字列 (Resources\Strings.resx と Strings.ja.resx) のテスト。
/// 英語と日本語で、キーとプレースホルダーがそろっていることを検証します。
/// </summary>
public partial class StringsTests
{
    private static readonly ResourceManager Manager =
        new("NoteBridge.App.Resources.Strings", typeof(AppInfoProvider).Assembly);

    /// <summary>
    /// 英語と日本語で、同じキーがすべてそろっていることを検証します。
    /// </summary>
    [Fact]
    public void 英語と日本語_同じキーがそろっている()
    {
        // Arrange
        var english = Load(CultureInfo.InvariantCulture);
        var japanese = Load(new CultureInfo("ja"));

        // Assert
        Assert.NotEmpty(english);
        Assert.Equal(english.Keys.Order(), japanese.Keys.Order());
    }

    /// <summary>
    /// 英語と日本語で、各キーのプレースホルダー ({0} など) が同じであることを検証します。
    /// </summary>
    [Fact]
    public void 英語と日本語_プレースホルダーが同じ()
    {
        // Arrange
        var english = Load(CultureInfo.InvariantCulture);
        var japanese = Load(new CultureInfo("ja"));

        // Assert
        foreach (var (key, value) in english)
        {
            Assert.True(japanese.ContainsKey(key), key);
            Assert.Equal(Placeholders(value), Placeholders(japanese[key]));
        }
    }

    /// <summary>
    /// 指定した言語のリソースだけを読み込みます (ほかの言語へは代替しません)。
    /// </summary>
    /// <param name="culture">言語。</param>
    /// <returns>キーと値。</returns>
    private static Dictionary<string, string> Load(CultureInfo culture)
    {
        var set = Manager.GetResourceSet(culture, createIfNotExists: true, tryParents: false);
        Assert.NotNull(set);

        return set!.Cast<DictionaryEntry>()
            .ToDictionary(entry => (string)entry.Key, entry => (string)entry.Value!);
    }

    /// <summary>
    /// 文字列に含まれるプレースホルダーを、重複なしで並べて返します。
    /// </summary>
    /// <param name="value">文字列。</param>
    /// <returns>プレースホルダーの一覧。</returns>
    private static string[] Placeholders(string value) =>
        PlaceholderPattern().Matches(value).Select(match => match.Value).Distinct().Order().ToArray();

    [GeneratedRegex(@"\{\d+(:[^}]*)?\}")]
    private static partial Regex PlaceholderPattern();
}
