using NoteBridge.Core.Local;

namespace NoteBridge.Core.Tests;

public class FileNameGeneratorTests
{
    [Theory]
    [InlineData("買い物リスト", "買い物リスト")]
    [InlineData(@"a\b/c:d*e?f""g<h>i|j", "a＼b／c：d＊e？f＂g＜h＞i｜j")]
    [InlineData("末尾のドット...", "末尾のドット")]
    [InlineData("  前後の空白  ", "前後の空白")]
    [InlineData("", "無題")]
    [InlineData("...", "無題")]
    [InlineData("CON", "CON_")]
    public void タイトルからファイル名を作る(string title, string expected)
    {
        FileNameGenerator.FromTitle(title).Should().Be(expected);
    }

    [Fact]
    public void 長いタイトルは100文字までにし_絵文字を途中で切らない()
    {
        var name = FileNameGenerator.FromTitle(new string('あ', 99) + "😀😀");

        name.Should().Be(new string('あ', 99));
        FileNameGenerator.FromTitle(new string('い', 150)).Should().HaveLength(100);
    }

    [Fact]
    public void 競合ファイルの名前は元の名前と日時から作り_競合ファイルとして見分けられる()
    {
        var name = FileNameGenerator.ConflictBaseName("メモ.md", new DateTimeOffset(2026, 12, 8, 14, 20, 0, TimeSpan.FromHours(9)));

        name.Should().Be("メモ (iPhone 競合 2026-12-08 1420)");
        FileNameGenerator.IsConflictFile(name + ".md").Should().BeTrue();
        FileNameGenerator.IsConflictFile(name + " (2).md").Should().BeTrue();
        FileNameGenerator.IsConflictFile("メモ.md").Should().BeFalse();
    }

    [Fact]
    public void 英語では競合ファイルと無題の名前を英語にする()
    {
        using var _ = TestCulture.Use("en-US");

        FileNameGenerator.ConflictBaseName("memo.md", new DateTimeOffset(2026, 12, 8, 14, 20, 0, TimeSpan.FromHours(9)))
            .Should().Be("memo (iPhone conflict 2026-12-08 1420)");
        FileNameGenerator.FromTitle("").Should().Be("Untitled");
    }

    [Theory]
    [InlineData("メモ (iPhone 競合 2026-12-08 1420).md")]
    [InlineData("memo (iPhone conflict 2026-12-08 1420).md")]
    [InlineData("memo (iPhone conflict 2026-12-08 1420) (3).txt")]
    public void 言語の設定によらず_日本語と英語の両方の競合ファイルを見分ける(string fileName)
    {
        using (TestCulture.Use("ja-JP"))
        {
            FileNameGenerator.IsConflictFile(fileName).Should().BeTrue();
        }
        using (TestCulture.Use("en-US"))
        {
            FileNameGenerator.IsConflictFile(fileName).Should().BeTrue();
        }
    }
}
