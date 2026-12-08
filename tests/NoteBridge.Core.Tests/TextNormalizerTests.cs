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
}
