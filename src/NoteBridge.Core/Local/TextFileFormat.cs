using System.Text;
using NoteBridge.Core.Conversion;
using NoteBridge.Core.Resources;

namespace NoteBridge.Core.Local;

/// <summary>
/// テキストファイルの文字コード・BOM・改行 (開発指示書 6.8)。
/// 既存のファイルはこの形を保って書き戻し、新規ファイルは設定の形で書く。
/// その文字コードで書けない文字があるときだけ、UTF-8 (BOM 付き) に変える (<see cref="ForText"/>)。
/// </summary>
public sealed record TextFileFormat(Encoding Encoding, bool HasBom, string NewLine, bool EndsWithNewLine)
{
    static TextFileFormat()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Shift_JIS (CP932)</summary>
    public static Encoding ShiftJis => Encoding.GetEncoding(932);

    /// <summary>設定の値から新規ファイルの形を作る</summary>
    /// <param name="encodingName">utf-8 (BOM なし)、utf-8-bom、shift_jis のどれか</param>
    /// <param name="newLine">CRLF または LF</param>
    public static TextFileFormat ForNewFile(string encodingName, string newLine)
    {
        var lineBreak = newLine.Trim().ToUpperInvariant() switch
        {
            "CRLF" => "\r\n",
            "LF" => "\n",
            _ => throw new ArgumentException(string.Format(Strings.NewLineInvalid, newLine), nameof(newLine)),
        };

        return NewFileEncodingName(encodingName) switch
        {
            "utf-8" => new TextFileFormat(new UTF8Encoding(false), false, lineBreak, true),
            "utf-8-bom" => new TextFileFormat(new UTF8Encoding(false), true, lineBreak, true),
            "shift_jis" => new TextFileFormat(ShiftJis, false, lineBreak, true),
            _ => throw new ArgumentException(string.Format(Strings.NewFileEncodingInvalid, encodingName), nameof(encodingName)),
        };
    }

    /// <summary>
    /// 新しいファイルの文字コードの名前を、決まった書き方 (utf-8、utf-8-bom、shift_jis) にそろえる。使えない名前なら null。
    /// 読むときに見分けられる文字コードだけを使う (ほかの文字コードで作ったファイルは、次の同期で正しく読めない)
    /// </summary>
    public static string? NewFileEncodingName(string encodingName)
    {
        ArgumentNullException.ThrowIfNull(encodingName);
        return encodingName.Trim().ToLowerInvariant() switch
        {
            "utf-8" or "utf8" => "utf-8",
            "utf-8-bom" or "utf8-bom" or "utf-8bom" => "utf-8-bom",
            "shift_jis" or "shift-jis" or "sjis" or "x-sjis" => "shift_jis",
            _ => null,
        };
    }

    /// <summary>
    /// バイト列の文字コードと改行を判定して、テキスト (改行は LF) にする。
    /// BOM があればそれに従い、無ければ UTF-8 として読み、不正なバイト列があれば Shift_JIS で読み直す。
    /// </summary>
    /// <exception cref="TextEncodingException">どの文字コードとしても正しく読めない (そのまま書き戻すとファイルが壊れる)</exception>
    public static (string Text, TextFileFormat Format) Decode(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        Encoding encoding;
        bool hasBom;
        string raw;
        if (bytes is [0xEF, 0xBB, 0xBF, ..])
        {
            encoding = new UTF8Encoding(false);
            hasBom = true;
            raw = GetStringStrictly(StrictUtf8, bytes, 3);
        }
        else if (bytes is [0xFF, 0xFE, ..])
        {
            encoding = new UnicodeEncoding(bigEndian: false, byteOrderMark: false);
            hasBom = true;
            raw = GetStringStrictly(new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true), bytes, 2);
        }
        else if (bytes is [0xFE, 0xFF, ..])
        {
            encoding = new UnicodeEncoding(bigEndian: true, byteOrderMark: false);
            hasBom = true;
            raw = GetStringStrictly(new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true), bytes, 2);
        }
        else
        {
            hasBom = false;
            try
            {
                raw = StrictUtf8.GetString(bytes);
                encoding = new UTF8Encoding(false);
            }
            catch (DecoderFallbackException)
            {
                encoding = ShiftJis;
                raw = encoding.GetString(bytes);
                if (!IsShiftJis(raw, bytes))
                {
                    throw new TextEncodingException();
                }
            }
        }

        var newLine = DetectNewLine(raw) ?? "\r\n";
        var endsWithNewLine = raw.EndsWith('\n') || raw.EndsWith('\r');
        var text = raw.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        if (endsWithNewLine)
        {
            text = text[..^1];
        }
        return (text, new TextFileFormat(encoding, hasBom, newLine, endsWithNewLine));
    }

    /// <summary>テキスト (改行は LF) を、この形のバイト列にする</summary>
    public byte[] Encode(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var body = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\n", NewLine, StringComparison.Ordinal);
        if (EndsWithNewLine)
        {
            body += NewLine;
        }
        var content = Encoding.GetBytes(body);
        if (!HasBom)
        {
            return content;
        }
        var preamble = BomOf(Encoding);
        return [.. preamble, .. content];
    }

    /// <summary>この形で書いて読み直したとき、同じ内容になるか (書けない文字が「?」などに置き換わらないか)</summary>
    public bool CanRepresent(string text)
    {
        try
        {
            return TextNormalizer.Normalize(Decode(Encode(text)).Text) == TextNormalizer.Normalize(text);
        }
        catch (TextEncodingException)
        {
            return false;
        }
    }

    /// <summary>テキストを書くための形。この文字コードで書けない文字 (Shift_JIS の絵文字など) があれば、UTF-8 (BOM 付き) に変える</summary>
    public TextFileFormat ForText(string text) =>
        CanRepresent(text) ? this : this with { Encoding = new UTF8Encoding(false), HasBom = true };

    private static string GetStringStrictly(Encoding strictEncoding, byte[] bytes, int offset)
    {
        try
        {
            return strictEncoding.GetString(bytes, offset, bytes.Length - offset);
        }
        catch (DecoderFallbackException ex)
        {
            throw new TextEncodingException(ex);
        }
    }

    /// <summary>
    /// Shift_JIS (CP932) のファイルとみなせるか。書き戻すと元のバイト列に戻るときだけ、Shift_JIS とみなす。
    /// 欧文の ANSI などのファイルを読み違えても、Shift_JIS のまま書き戻す限り、メモで変わっていない行が壊れないようにするため
    /// (メモに Shift_JIS に無い文字が入ると、読み違えたまま UTF-8 に変わる。<see cref="ForText"/>)。
    /// 割り当ての無い符号 (「・」に置き換わる) と、「髙」など 2 つの符号を持つ文字の、書くときに使わないほうの符号は、元に戻らないので断る。
    /// 外字などは元に戻るが、欧文の「ñ」や「€」の符号と重なるので、これも断る。
    /// </summary>
    private static bool IsShiftJis(string text, byte[] bytes) =>
        ShiftJis.GetBytes(text).AsSpan().SequenceEqual(bytes)
        && !text.Any(c => c is '\u0080' or '\u00A0' or (>= '\uE000' and <= '\uF8FF'));

    private static byte[] BomOf(Encoding encoding) => encoding switch
    {
        UTF8Encoding => [0xEF, 0xBB, 0xBF],
        UnicodeEncoding { CodePage: 1201 } => [0xFE, 0xFF],
        UnicodeEncoding => [0xFF, 0xFE],
        _ => encoding.GetPreamble(),
    };

    private static string? DetectNewLine(string text)
    {
        var index = text.IndexOfAny(['\r', '\n']);
        if (index < 0)
        {
            return null;
        }
        if (text[index] == '\n')
        {
            return "\n";
        }
        return index + 1 < text.Length && text[index + 1] == '\n' ? "\r\n" : "\r";
    }
}
