using NoteBridge.Core.Conversion;

namespace NoteBridge.Core.Tests;

public class NoteHtmlConverterTests
{
    private const string Body = "<html><head></head><body style=\"overflow-wrap: break-word; -webkit-nbsp-mode: space; line-break: after-white-space;\">";

    // docs/note-format.md の実データ (iOS 27.2.1)
    [Theory]
    [InlineData(Body + "テスト1行</body></html>", "テスト1行")]
    [InlineData(Body + "テスト複数行<div>2行目</div><div><br></div><div>4行目</div></body></html>", "テスト複数行\n2行目\n\n4行目")]
    [InlineData(Body + "テスト記号<div>&lt;タグ&gt; &amp; “引用” ‘single’ &nbsp;&gt; 終わり 😄</div></body></html>", "テスト記号\n<タグ> & “引用” ‘single’  > 終わり 😄")]
    [InlineData(Body + "テスト<b>太字</b><div>ここを<b>太字</b></div></body></html>", "テスト太字\nここを太字")]
    [InlineData(Body + "テスト画像<div><object type=\"application/x-apple-msg-attachment\" data=\"cid:X@mobilenotes.apple.com\"></object><br></div></body></html>", "テスト画像\n")]
    [InlineData(Body + "テスト記号<div>&lt;タグ&gt; &amp; “引用”&nbsp;</div></body></html>", "テスト記号\n<タグ> & “引用” ")]
    [InlineData(Body + "テスト画像<div><br></div></body></html>", "テスト画像\n")]
    public void iPhoneの実データをテキストにできる(string html, string expected)
    {
        NoteHtmlConverter.ToText(html).Should().Be(expected);
    }

    [Theory]
    [InlineData("<html><body><div>1行目</div><div>2行目</div></body></html>", "1行目\n2行目")]
    [InlineData("<html><body><p>段落</p><ul><li>a</li><li>b</li></ul></body></html>", "段落\na\nb")]
    [InlineData("<html><body>a<br>b<br><br>c</body></html>", "a\nb\n\nc")]
    [InlineData("<html><body><div>a<br></div><div>b</div></body></html>", "a\nb")]
    [InlineData("<html><body><div><div>入れ子</div></div><div>次</div></body></html>", "入れ子\n次")]
    [InlineData("<html><body>  前後の空白  <div>a   b</div></body></html>", "前後の空白\na b")]
    [InlineData("<html><body></body></html>", "")]
    [InlineData("", "")]
    public void 想定と違う形のHTMLもテキストにできる(string html, string expected)
    {
        NoteHtmlConverter.ToText(html).Should().Be(expected);
    }

    [Fact]
    public void テキストをiPhoneと同じ形のHTMLにする()
    {
        NoteHtmlConverter.ToHtml("テスト複数行\n2行目\n\n4行目").Should().Be(
            Body + "テスト複数行<div>2行目</div><div><br></div><div>4行目</div></body></html>");
    }

    [Fact]
    public void 記号をエスケープし空白はWebKitと同じ規則でnbspにする()
    {
        NoteHtmlConverter.ToHtml("テスト記号\n<タグ> & \"引用\"  > 終わり ").Should().Be(
            Body + "テスト記号<div>&lt;タグ&gt; &amp; \"引用\" &nbsp;&gt; 終わり&nbsp;</div></body></html>");
    }

    [Theory]
    [InlineData("1行だけ")]
    [InlineData("タイトル\n2行目\n\n4行目")]
    [InlineData("記号 < > & \" ' と &amp; &lt;br&gt; の文字列")]
    [InlineData("絵文字 😀👨‍👩‍👧 と 結合文字 が゙")]
    [InlineData(" 行頭の空白\n行末の空白 \n  2 つ  続く   空白  \n \n全角　空白")]
    [InlineData("タブ\tを含む\t\t行\n\t行頭のタブ")]
    [InlineData("\n1行目が空")]
    [InlineData("途中に\n\n\n空行が続く")]
    [InlineData("<div>タグのような文字</div><br>")]
    [InlineData("")]
    public void テキストからHTMLにしてテキストに戻すと元に戻る(string text)
    {
        var expected = TextNormalizer.Normalize(text);

        NoteHtmlConverter.ToText(NoteHtmlConverter.ToHtml(text)).Should().Be(expected);
    }

    [Theory]
    [InlineData("<object type=\"application/x-apple-msg-attachment\"></object>", true)]
    [InlineData("<img src=\"cid:x\">", true)]
    [InlineData("<table><tr><td>a</td></tr></table>", true)]
    [InlineData("<ul><li><input type=\"checkbox\">a</li></ul>", true)]
    [InlineData("a<div><b>太字</b></div>", false)]
    public void テキストにすると失われる内容を見分ける(string body, bool expected)
    {
        NoteHtmlConverter.ContainsUnsupportedContent(Body + body + "</body></html>").Should().Be(expected);
    }
}
