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

        var normalized = NormalizeCharacters(text
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n'));

        // 末尾の空白行 (空白だけの行を含む) と、最後の改行を除く
        var lines = normalized.Split('\n').ToList();
        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1]))
        {
            lines.RemoveAt(lines.Count - 1);
        }
        return string.Join('\n', lines);
    }

    /// <summary>
    /// メモの内容 (正規化済み) をファイルに書くとき、変わっていない行を、ファイルの元の行に戻す。
    /// 旧字体の「神」(U+FA19) や「Å」(U+212B) などは、正規化で別の文字になる。そのまま書くと、編集していない行の文字まで変わるため。
    /// 返すテキストは、正規化すれば <paramref name="text"/> と同じになる
    /// </summary>
    /// <param name="original">今のファイルの内容 (改行は LF)</param>
    /// <param name="text">書く内容 (改行は LF)</param>
    public static string KeepUnchangedLines(string original, string text)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(text);

        // 正規化すると同じになる行が複数あれば、上から順に使う
        var originals = new Dictionary<string, Queue<string>>(StringComparer.Ordinal);
        var hasChange = false;
        foreach (var line in original.Split('\n'))
        {
            var key = NormalizeCharacters(line);
            hasChange |= key != line;
            if (!originals.TryGetValue(key, out var lines))
            {
                originals[key] = lines = new Queue<string>();
            }
            lines.Enqueue(line);
        }
        if (!hasChange)
        {
            return text;
        }
        return string.Join('\n', text.Split('\n').Select(line =>
            originals.TryGetValue(NormalizeCharacters(line), out var lines)
                ? lines.Count > 1 ? lines.Dequeue() : lines.Peek()
                : line));
    }

    private static string NormalizeCharacters(string text) => text.Replace('\u00A0', ' ').Normalize(NormalizationForm.FormC);

    /// <summary>正規化したテキストの SHA-256 (16 進の小文字)</summary>
    public static string Hash(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Normalize(text))));
}
