using NoteBridge.Core.Conversion;

namespace NoteBridge.Core.Tests;

public class TextNormalizerTests
{
    [Theory]
    [InlineData("a\r\nb\rc\n", "a\nb\nc")]
    [InlineData("a\n\n \n\t\n", "a")]
    [InlineData("a\n\nb", "a\n\nb")]
    [InlineData("末尾の空白は残す  ", "末尾の空白は残す  ")]
    [InlineData("ノーブレーク スペース", "ノーブレーク スペース")]
    [InlineData("が", "が")]
    [InlineData("\n\n", "")]
    public void 改行と末尾の空白行とNFCとノーブレークスペースをそろえる(string text, string expected)
    {
        TextNormalizer.Normalize(text).Should().Be(expected);
    }

    [Fact]
    public void 改行コードや末尾の空行が違っても同じハッシュになる()
    {
        TextNormalizer.Hash("a\r\nb\r\n\r\n").Should().Be(TextNormalizer.Hash("a\nb"));
        TextNormalizer.Hash("a\nb").Should().NotBe(TextNormalizer.Hash("a\nc"));
    }

    [Theory]
    [InlineData("\uFA19社\nA", "\u795E社\nB", "\uFA19社\nB")] // 旧字体の「神」
    [InlineData("\u212B\nA", "追加\n\u00C5\nA", "追加\n\u212B\nA")] // オングストローム記号
    [InlineData("a\u00A0b\n1", "a b\n2", "a\u00A0b\n2")]
    [InlineData("か\u3099\nA", "が\nB", "か\u3099\nB")] // 分かれた濁点
    [InlineData("\uFA19\n\u795E\n1", "\u795E\n\u795E\n2", "\uFA19\n\u795E\n2")] // 同じになる行が複数あれば、上から順に使う
    [InlineData("\uFA19\n1", "\u795E様\n1", "\u795E様\n1")] // 変わった行は、書く内容のまま
    [InlineData("a\nb", "a\nc", "a\nc")]
    public void 変わっていない行は_ファイルの元の文字に戻す(string original, string text, string expected)
    {
        var kept = TextNormalizer.KeepUnchangedLines(original, text);

        kept.Should().Be(expected);
        TextNormalizer.Normalize(kept).Should().Be(TextNormalizer.Normalize(text), "メモと比べる内容は変えない");
    }
}
