// NoteBridge の CLI。コマンドは各フェーズで実装する (docs/NoteBridge_開発指示書.md の 9 章)
//   dump                     … フェーズ 0: 同期する IMAP フォルダーを読み取り専用 (EXAMINE) で開き、生の MIME を .eml で出力する
//   sync --once [--dry-run]  … フェーズ 2: 1 回だけ同期する。--dry-run は変更内容をログに出すだけで書き込まない
//   watch                    … フェーズ 2: フォルダー監視と定期同期を前景で行う

const string Usage = """
    使い方: notebridge <コマンド> [オプション]

    コマンド:
      dump                     同期する IMAP フォルダーのメモを .eml で出力する (読み取りのみ)
      sync --once [--dry-run]  1 回だけ同期する
      watch                    フォルダー監視と定期同期を続ける
    """;

if (args.Length == 0)
{
    Console.WriteLine(Usage);
    return 1;
}

switch (args[0])
{
    case "dump":
    case "sync":
    case "watch":
        Console.Error.WriteLine($"{args[0]} はまだ実装していません。");
        return 1;
    default:
        Console.Error.WriteLine($"不明なコマンドです: {args[0]}");
        Console.WriteLine(Usage);
        return 1;
}
