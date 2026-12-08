using System.Security.Cryptography;
using System.Text;

namespace NoteBridge.Core.Conversion;

/// <summary>
/// ファイルとメモの内容を比べるための正規化 (開発指示書 6.5)。
/// 改行を LF にそろえ、末尾の空白行を除き、NFC にし、U+00A0 を普通の空白にする。
/// </summary>
public static class TextNormalizer
{
    public static string Normalize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var normalized = text
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Replace(' ', ' ')
            .Normalize(NormalizationForm.FormC);

        // 末尾の空白行 (空白だけの行を含む) と、最後の改行を除く
        var lines = normalized.Split('\n').ToList();
        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1]))
        {
            lines.RemoveAt(lines.Count - 1);
        }
        return string.Join('\n', lines);
    }

    /// <summary>正規化したテキストの SHA-256 (16 進の小文字)</summary>
    public static string Hash(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Normalize(text))));
}
