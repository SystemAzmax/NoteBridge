using System.Globalization;
using System.Text.RegularExpressions;
using System.Text;
using NoteBridge.Core.Resources;

namespace NoteBridge.Core.Local;

/// <summary>メモのタイトルからファイル名を作る (開発指示書 6.4)</summary>
public static partial class FileNameGenerator
{
    /// <summary>ファイル名 (拡張子を除く) の長さの上限 (文字数)</summary>
    public const int MaxLength = 100;

    /// <summary>タイトルが空のときのファイル名 (表示言語に合わせて「無題」か「Untitled」)</summary>
    public static string Untitled => Strings.FileNameUntitled;

    private static readonly Dictionary<char, char> FullWidth = new()
    {
        ['\\'] = '＼', ['/'] = '／', [':'] = '：', ['*'] = '＊', ['?'] = '？',
        ['"'] = '＂', ['<'] = '＜', ['>'] = '＞', ['|'] = '｜',
    };

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// タイトルをファイル名 (拡張子なし) にする。Windows で使えない文字は全角にし、
    /// 制御文字は除き、100 文字までに切り詰め、末尾のドットと空白を除く。
    /// 同期の対象から外す名前 (<see cref="IsExcludedName"/>) になるときは「_」を足す。
    /// 外れる名前のままだと、作ったファイルが次の同期の一覧に出ず、削除されたとみなされるため。
    /// </summary>
    public static string FromTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);

        var builder = new StringBuilder(title.Length);
        foreach (var c in title)
        {
            if (FullWidth.TryGetValue(c, out var replacement))
            {
                builder.Append(replacement);
            }
            else if (!char.IsControl(c))
            {
                builder.Append(c);
            }
        }

        var name = builder.ToString().Trim();
        if (HasTemporaryPrefix(name))
        {
            name = "_" + name;
        }
        name = Truncate(name, MaxLength).TrimEnd('.', ' ', '　');
        if (name.Length == 0)
        {
            return Untitled;
        }

        // Windows の古い版では、「NUL.memo」のように最初のドットより前が予約名のときも、予約名として扱われる
        var stem = name.Split('.', 2)[0].TrimEnd(' ');
        if (ReservedNames.Contains(stem))
        {
            name = Truncate(stem + "_" + name[stem.Length..], MaxLength).TrimEnd('.', ' ', '　');
        }
        // 切り詰めたあとに競合ファイルの形になることもあるので、最後に確かめる
        return ConflictPattern().IsMatch(name) ? Truncate(name, MaxLength - 1) + "_" : name;
    }

    /// <summary>同期の対象から外す名前か (エディターなどの一時ファイルと、競合ファイル。開発指示書 6.1)</summary>
    public static bool IsExcludedName(string fileName) => HasTemporaryPrefix(fileName) || IsConflictFile(fileName);

    private static bool HasTemporaryPrefix(string name) =>
        name.StartsWith('~') || name.StartsWith(".~lock", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 使われていないファイル名を選ぶ。同名があれば「名前 (2).txt」「名前 (3).txt」… にする。
    /// </summary>
    /// <param name="isTaken">そのファイル名が使われているか (大文字・小文字は区別しない前提)</param>
    public static string MakeUnique(string baseName, string extension, Func<string, bool> isTaken)
    {
        var candidate = baseName + extension;
        for (var n = 2; isTaken(candidate); n++)
        {
            candidate = $"{baseName} ({n}){extension}";
        }
        return candidate;
    }

    /// <summary>
    /// 競合ファイルの名前 (開発指示書 6.5)。拡張子は元のファイルに合わせる。
    /// 表示言語に合わせて「名前 (iPhone 競合 yyyy-MM-dd HHmm)」か「名前 (iPhone conflict yyyy-MM-dd HHmm)」にする
    /// </summary>
    public static string ConflictBaseName(string fileName, DateTimeOffset at) =>
        string.Format(Strings.FileNameConflict, Path.GetFileNameWithoutExtension(fileName), at.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture));

    /// <summary>競合ファイルか (競合ファイルは同期しない)</summary>
    public static bool IsConflictFile(string fileName) => ConflictPattern().IsMatch(Path.GetFileNameWithoutExtension(fileName));

    /// <summary>サロゲートペアや結合文字を分けないように、文字 (書記素) 単位で切り詰める</summary>
    private static string Truncate(string value, int maxLength)
    {
        if (value.Length <= maxLength)
        {
            return value;
        }
        var builder = new StringBuilder();
        var enumerator = StringInfo.GetTextElementEnumerator(value);
        while (enumerator.MoveNext())
        {
            var element = enumerator.GetTextElement();
            if (builder.Length + element.Length > maxLength)
            {
                break;
            }
            builder.Append(element);
        }
        return builder.ToString();
    }

    // 言語の設定を変えたあとも前に作った競合ファイルを見分けられるよう、日本語と英語の両方の名前に合わせる
    [GeneratedRegex(@" \(iPhone (競合|conflict) \d{4}-\d{2}-\d{2} \d{4}\)( \(\d+\))?$")]
    private static partial Regex ConflictPattern();
}
