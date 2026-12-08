namespace NoteBridge.Cli;

/// <summary>コマンドの引数 (--name value 形式のオプションと、値を取らないスイッチ)</summary>
internal sealed class CommandArgs
{
    private readonly Dictionary<string, string> _options = new(StringComparer.Ordinal);
    private readonly HashSet<string> _switches = new(StringComparer.Ordinal);

    private CommandArgs()
    {
    }

    /// <summary>
    /// 引数を解析する。知らないオプションがあれば例外にする (打ち間違いで意図しない動きをさせない)。
    /// </summary>
    public static CommandArgs Parse(IEnumerable<string> args, IReadOnlyCollection<string> optionNames, IReadOnlyCollection<string> switchNames)
    {
        var result = new CommandArgs();
        using var e = args.GetEnumerator();
        while (e.MoveNext())
        {
            var arg = e.Current;
            if (optionNames.Contains(arg))
            {
                if (!e.MoveNext() || e.Current.StartsWith("--", StringComparison.Ordinal))
                {
                    throw new CommandLineException($"{arg} の値がありません。");
                }
                result._options[arg] = e.Current;
            }
            else if (switchNames.Contains(arg))
            {
                result._switches.Add(arg);
            }
            else
            {
                throw new CommandLineException($"不明な引数です: {arg}");
            }
        }
        return result;
    }

    public string? Get(string name) => _options.GetValueOrDefault(name);

    public bool Has(string name) => _switches.Contains(name);
}

/// <summary>引数の誤り。使い方を表示して終わる</summary>
internal sealed class CommandLineException(string message) : Exception(message);
