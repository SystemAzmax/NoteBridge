using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace NoteBridge.Core.Conversion;

/// <summary>
/// メモの本文 (HTML) とテキストを相互に変換する (開発指示書 5.2 と 6.7)。
/// HTML → テキストは、ブラウザーが表示するときの改行と空白の扱いに合わせる。
/// テキスト → HTML は、iPhone が保存する形 (1 行目は body の直下、2 行目以降は div) に合わせる。
/// </summary>
public static class NoteHtmlConverter
{
    /// <summary>iPhone が body に付ける style</summary>
    public const string BodyStyle = "overflow-wrap: break-word; -webkit-nbsp-mode: space; line-break: after-white-space;";

    private static readonly HashSet<string> BlockElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "address", "article", "aside", "blockquote", "dd", "details", "dialog", "div", "dl", "dt",
        "fieldset", "figcaption", "figure", "footer", "form", "h1", "h2", "h3", "h4", "h5", "h6",
        "header", "hr", "li", "main", "nav", "ol", "p", "pre", "section", "table", "tr", "ul",
    };

    private static readonly HashSet<string> IgnoredElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "head", "script", "style", "template", "title",
    };

    /// <summary>
    /// 読み取り専用として扱う要素 (テキストにすると失われる内容)。
    /// チェックリストは Gmail のメモでは作れないが、念のため input も含める。
    /// </summary>
    private static readonly string[] UnsupportedSelectors =
        ["img", "object", "embed", "table", "input", "iframe", "video", "audio", "picture", "svg", "canvas"];

    /// <summary>HTML をテキストにする。行は LF で区切る</summary>
    public static string ToText(string html)
    {
        ArgumentNullException.ThrowIfNull(html);

        var document = new HtmlParser().ParseDocument(html);
        var writer = new LineWriter();
        if (document.Body is not null)
        {
            Walk(document.Body, writer, preformatted: false);
        }
        return writer.Finish();
    }

    /// <summary>テキストにすると失われる要素 (画像、表、チェックリストなど) が HTML にあるか</summary>
    public static bool ContainsUnsupportedContent(string html)
    {
        ArgumentNullException.ThrowIfNull(html);

        var document = new HtmlParser().ParseDocument(html);
        return document.QuerySelector(string.Join(',', UnsupportedSelectors)) is not null;
    }

    /// <summary>テキストを、iPhone が保存する形の HTML にする。テキストは先に正規化する</summary>
    public static string ToHtml(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var lines = TextNormalizer.Normalize(text).Split('\n');
        var html = new StringBuilder();
        html.Append("<html><head></head><body style=\"").Append(BodyStyle).Append("\">");

        if (lines.Length == 1 && lines[0].Length == 0)
        {
            // 空のメモ
        }
        else
        {
            // 1 行目は div で囲まない。空なら <br> だけを置く
            html.Append(lines[0].Length == 0 ? "<br>" : EncodeLine(lines[0]));
            foreach (var line in lines.Skip(1))
            {
                html.Append("<div>").Append(line.Length == 0 ? "<br>" : EncodeLine(line)).Append("</div>");
            }
        }

        html.Append("</body></html>");
        return html.ToString();
    }

    /// <summary>
    /// 1 行を HTML にする。空白は WebKit の編集と同じく、行頭・行末・続く空白の 2 つ目を &amp;nbsp; にする。
    /// タブは iPhone と同じく white-space:pre の span に入れる。
    /// </summary>
    private static string EncodeLine(string line)
    {
        var result = new StringBuilder();
        var previousWasCollapsibleSpace = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            switch (c)
            {
                case ' ':
                    var atEdge = i == 0 || i == line.Length - 1;
                    if (atEdge || previousWasCollapsibleSpace)
                    {
                        result.Append("&nbsp;");
                        previousWasCollapsibleSpace = false;
                    }
                    else
                    {
                        result.Append(' ');
                        previousWasCollapsibleSpace = true;
                    }
                    continue;
                case '\t':
                    result.Append("<span class=\"Apple-tab-span\" style=\"white-space:pre\">\t</span>");
                    break;
                case '&':
                    result.Append("&amp;");
                    break;
                case '<':
                    result.Append("&lt;");
                    break;
                case '>':
                    result.Append("&gt;");
                    break;
                default:
                    result.Append(c);
                    break;
            }
            previousWasCollapsibleSpace = false;
        }
        return result.ToString();
    }

    private static void Walk(INode node, LineWriter writer, bool preformatted)
    {
        foreach (var child in node.ChildNodes)
        {
            switch (child)
            {
                case IText text:
                    writer.AppendText(text.Data, preformatted);
                    break;
                case IElement element:
                    WalkElement(element, writer, preformatted);
                    break;
            }
        }
    }

    private static void WalkElement(IElement element, LineWriter writer, bool preformatted)
    {
        var name = element.LocalName;
        if (IgnoredElements.Contains(name))
        {
            return;
        }
        if (name.Equals("br", StringComparison.OrdinalIgnoreCase))
        {
            writer.LineBreak();
            return;
        }

        var childPreformatted = preformatted || IsPreformatted(element);
        if (BlockElements.Contains(name))
        {
            writer.EndLineIfStarted();
            Walk(element, writer, childPreformatted);
            writer.EndLineIfStarted();
        }
        else
        {
            Walk(element, writer, childPreformatted);
        }
    }

    private static bool IsPreformatted(IElement element)
    {
        if (element.LocalName.Equals("pre", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        var style = element.GetAttribute("style");
        if (style is null)
        {
            return false;
        }
        var compact = style.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();
        return compact.Contains("white-space:pre", StringComparison.Ordinal);
    }

    /// <summary>
    /// ブラウザーの表示に合わせて行を組み立てる。
    /// 普通の空白 (改行・タブを含む) は続けば 1 つにまとめ、行頭と行末では消す。&amp;nbsp; は普通の空白として残す。
    /// </summary>
    private sealed class LineWriter
    {
        /// <summary>まとめられる空白の目印 (行を確定するときに空白にする)</summary>
        private const char Collapsible = '\u0001';

        private readonly List<string> _lines = [];
        private readonly StringBuilder _current = new();

        public void AppendText(string text, bool preformatted)
        {
            foreach (var c in text)
            {
                if (preformatted)
                {
                    if (c == '\n')
                    {
                        LineBreak();
                    }
                    else if (c != '\r')
                    {
                        _current.Append(c);
                    }
                }
                else if (c is ' ' or '\t' or '\n' or '\r' or '\f')
                {
                    if (_current.Length == 0 || _current[^1] != Collapsible)
                    {
                        _current.Append(Collapsible);
                    }
                }
                else
                {
                    _current.Append(c);
                }
            }
        }

        /// <summary>&lt;br&gt;: 今の行を確定する (空でも 1 行になる)</summary>
        public void LineBreak()
        {
            _lines.Add(Finalize(_current.ToString()));
            _current.Clear();
        }

        /// <summary>ブロックの始まりと終わり: 今の行に中身があれば確定する</summary>
        public void EndLineIfStarted()
        {
            if (HasContent())
            {
                LineBreak();
            }
            else
            {
                _current.Clear();
            }
        }

        public string Finish()
        {
            EndLineIfStarted();
            return string.Join('\n', _lines);
        }

        private bool HasContent()
        {
            foreach (var c in _current.ToString())
            {
                if (c != Collapsible)
                {
                    return true;
                }
            }
            return false;
        }

        private static string Finalize(string line) =>
            line
                .Trim(Collapsible)
                .Replace(Collapsible, ' ')
                .Replace(' ', ' ');
    }
}
