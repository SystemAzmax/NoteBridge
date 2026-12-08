// NoteBridge の CLI。コマンドは各フェーズで実装する (docs/NoteBridge_開発指示書.md の 9 章)
//   dump                     … フェーズ 0: IMAP フォルダーを読み取り専用 (EXAMINE) で開き、生の MIME を .eml で出力する
//   credential               … アプリパスワードを資格情報マネージャーに保存する・消す
//   sync --once [--dry-run]  … フェーズ 2: 1 回だけ同期する。--dry-run は変更内容をログに出すだけで書き込まない
//   watch                    … フェーズ 2: フォルダー監視と定期同期を前景で行う

using MailKit;
using MailKit.Net.Imap;
using Microsoft.Extensions.Logging;
using NoteBridge.Cli;
using NoteBridge.Core;
using NoteBridge.Core.Services;
using Serilog;
using Serilog.Extensions.Logging;

// CLI (開発用) の表示は日本語だけ。Core の文字列 (設定のエラー、同期の結果、競合ファイルの名前など) も日本語にそろえる
AppLanguage.Apply(AppLanguage.JAPANESE);

var usage = $"""
    使い方: notebridge <コマンド> [オプション]

    コマンド:
    {DumpCommand.Usage}
    {CredentialCommand.Usage}
    {SyncCommand.Usage}

    --user を省くと、{AppPaths.SettingsFile} の Imap.UserName を使う。
    sync と watch は、{AppPaths.SettingsFile} の設定で同期する。
    """;

if (args.Length == 0)
{
    Console.WriteLine(usage);
    return 1;
}

// ログには本文と認証情報を出さない (タイトルと UUID まで)
Log.Logger = new LoggerConfiguration()
    .WriteTo.File(Path.Combine(AppPaths.LogFolder, "cli-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14)
    .CreateLogger();
using var loggerFactory = new SerilogLoggerFactory(Log.Logger, dispose: true);
var logger = loggerFactory.CreateLogger("notebridge");

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
};

try
{
    switch (args[0])
    {
        case "dump":
            return await new DumpCommand(logger).RunAsync(args.Skip(1), cancellation.Token);
        case "credential":
            return CredentialCommand.Run(args.Skip(1).ToList());
        case "sync":
            return await new SyncCommand(logger).RunOnceAsync(args.Skip(1), cancellation.Token);
        case "watch":
            return await new SyncCommand(logger).WatchAsync(args.Skip(1), cancellation.Token);
        default:
            Console.Error.WriteLine($"不明なコマンドです: {args[0]}");
            Console.WriteLine(usage);
            return 1;
    }
}
catch (CommandLineException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("中止しました。");
    return 1;
}
catch (NoteBridge.Core.Notes.NoteStoreConnectionException ex)
{
    Console.Error.WriteLine($"{ex.Message} ({ex.InnerException?.Message})");
    logger.LogError(ex, "IMAP に接続できませんでした");
    return 1;
}
catch (FolderNotFoundException ex)
{
    Console.Error.WriteLine($"IMAP フォルダーが見つかりません: {ex.FolderName} (dump --list-folders で名前を確かめてください)");
    return 1;
}
catch (Exception ex) when (ex is ImapCommandException or ImapProtocolException or IOException or System.Net.Sockets.SocketException)
{
    Console.Error.WriteLine($"IMAP の処理に失敗しました: {ex.Message}");
    logger.LogError(ex, "IMAP の処理に失敗しました");
    return 1;
}
