using System.Text;
using NoteBridge.Core.Resources;

namespace NoteBridge.Core.Local;

/// <summary>
/// テキストファイルの文字コード・BOM・改行 (開発指示書 6.8)。
/// 既存のファイルはこの形を保って書き戻し、新規ファイルは設定の形で書く。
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
    /// <param name="encodingName">utf-8 (BOM なし)、utf-8-bom、shift_jis など</param>
    /// <param name="newLine">CRLF または LF</param>
    public static TextFileFormat ForNewFile(string encodingName, string newLine)
    {
        var lineBreak = newLine.Trim().ToUpperInvariant() switch
        {
            "CRLF" => "\r\n",
            "LF" => "\n",
            _ => throw new ArgumentException(string.Format(Strings.NewLineInvalid, newLine), nameof(newLine)),
        };

        var name = encodingName.Trim().ToLowerInvariant();
        return name switch
        {
            "utf-8" or "utf8" => new TextFileFormat(new UTF8Encoding(false), false, lineBreak, true),
            "utf-8-bom" or "utf8-bom" or "utf-8bom" => new TextFileFormat(new UTF8Encoding(false), true, lineBreak, true),
            _ => new TextFileFormat(Encoding.GetEncoding(name), false, lineBreak, true),
        };
    }

    /// <summary>
    /// バイト列の文字コードと改行を判定して、テキスト (改行は LF) にする。
    /// BOM があればそれに従い、無ければ UTF-8 として読み、不正なバイト列があれば Shift_JIS で読み直す。
    /// </summary>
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
            raw = encoding.GetString(bytes, 3, bytes.Length - 3);
        }
        else if (bytes is [0xFF, 0xFE, ..])
        {
            encoding = new UnicodeEncoding(bigEndian: false, byteOrderMark: false);
            hasBom = true;
            raw = encoding.GetString(bytes, 2, bytes.Length - 2);
        }
        else if (bytes is [0xFE, 0xFF, ..])
        {
            encoding = new UnicodeEncoding(bigEndian: true, byteOrderMark: false);
            hasBom = true;
            raw = encoding.GetString(bytes, 2, bytes.Length - 2);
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
