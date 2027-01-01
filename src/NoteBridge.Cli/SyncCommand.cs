using Microsoft.Extensions.Logging;
using NoteBridge.Core;
using NoteBridge.Core.Sync;

namespace NoteBridge.Cli;

/// <summary>フェーズ 2 の sync / watch コマンド。設定は settings.json から読む</summary>
internal sealed class SyncCommand(ILogger logger)
{
    public const string Usage = """
          sync --once [--dry-run]
              1 回だけ同期する。--dry-run は、することを表示するだけで何も書き込まない
              初回は、先にドライランの結果を表示し、確認してから同期する
          watch [--dry-run]
              フォルダー監視と定期同期を続ける (Ctrl+C で止める)。初回の同期は sync --once で済ませておく
        """;

    private static readonly string[] SwitchNames = ["--once", "--dry-run"];

    public async Task<int> RunOnceAsync(IEnumerable<string> rawArgs, CancellationToken cancellationToken)
    {
        var args = CommandArgs.Parse(rawArgs, [], SwitchNames);
        if (!args.Has("--once"))
        {
            throw new CommandLineException("sync には --once を付けてください (同期を続けるときは watch を使います)。");
        }

        using var context = await OpenSessionAsync(logger, cancellationToken);
        var dryRun = args.Has("--dry-run") || context.Settings.DryRun;

        // 初回の組のうち、フォルダーが見つからず、することを見せられなかったもの。確認していないので同期しない
        var notShown = new HashSet<SyncFolderSession>();
        if (context.IsFirstSync && !dryRun)
        {
            // 初回の同期は、ドライランの結果を見せて確認を取る (開発指示書 7 章)。初回の組だけを見せ、まとめて確認する
            if (Console.IsInputRedirected)
            {
                throw new CommandLineException("初回の同期は確認が必要です。コンソールから実行してください。");
            }
            Console.WriteLine("初回の同期です。まず、することを表示します (まだ何も書き込みません)。");
            var first = context.Folders.Where(f => f.IsFirstSync).ToList();
            foreach (var folder in first)
            {
                Console.WriteLine(folder.Name);
                if (await SyncFolderAsync(folder, dryRun: true, cancellationToken) is null)
                {
                    notShown.Add(folder);
                }
            }
            if (notShown.Count < first.Count)
            {
                Console.Write("この内容で同期しますか？ [y/N]: ");
                if (!string.Equals(Console.ReadLine()?.Trim(), "y", StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine("同期しませんでした。");
                    return 1;
                }
            }
        }

        var hasErrors = notShown.Count > 0;
        foreach (var folder in context.Folders.Where(f => !notShown.Contains(f)))
        {
            Console.WriteLine(folder.Name);
            var report = await SyncFolderAsync(folder, dryRun, cancellationToken);
            hasErrors |= report is null || report.HasErrors;
            if (!dryRun && report is not null)
            {
                folder.MarkSynced();
            }
        }
        await context.Provider.DisconnectAsync(CancellationToken.None);
        return hasErrors ? 2 : 0;
    }

    /// <summary>組 1 つを同期して、結果を表示する。フォルダーが見つからなければ、そのことを表示して null を返す (ほかの組は続ける)</summary>
    private async Task<SyncReport?> SyncFolderAsync(SyncFolderSession folder, bool dryRun, CancellationToken cancellationToken)
    {
        var report = new SyncReport(dryRun);
        try
        {
            await folder.Engine.SyncOnceAsync(report, cancellationToken);
            ReportPrinter.Print(report);
            return report;
        }
        catch (Exception ex)
        {
            if (report.Actions.Count > 0)
            {
                // 途中で打ち切っても、それまでにしたことは表示する (次の同期では表示しないため)
                ReportPrinter.Print(report);
            }
            if (ex is not DirectoryNotFoundException)
            {
                throw;
            }
            logger.LogError(ex, "同期に失敗しました: {Folder}", folder.Name);
            Console.Error.WriteLine($"  同期できませんでした: {ex.Message}");
            return null;
        }
    }

    public async Task<int> WatchAsync(IEnumerable<string> rawArgs, CancellationToken cancellationToken)
    {
        var args = CommandArgs.Parse(rawArgs, [], ["--dry-run"]);
        using var context = await OpenSessionAsync(logger, cancellationToken);
        var dryRun = args.Has("--dry-run") || context.Settings.DryRun;
        if (context.IsFirstSync && !dryRun)
        {
            var names = string.Join("\n", context.Folders.Where(f => f.IsFirstSync).Select(f => "  " + f.Name));
            throw new CommandLineException($"初回の同期がまだの組があります。先に notebridge sync --once で、内容を確かめて同期してください。\n{names}");
        }

        var service = context.CreateService(dryRun, logger);
        var reason = "";
        service.SyncStarted += r => reason = r;
        service.FolderSynced += result =>
        {
            if (result.Report.Actions.Count > 0)
            {
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] 同期しました ({reason}): {result.Folder.Name}");
                ReportPrinter.Print(result.Report);
            }
        };
        service.FolderInterrupted += result =>
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] 同期を途中で打ち切りました ({reason}): {result.Folder.Name}");
            ReportPrinter.Print(result.Report);
        };
        service.SyncFailed += (ex, wait) =>
            Console.Error.WriteLine($"[{DateTime.Now:HH:mm:ss}] 同期に失敗しました: {ex.Message} ({wait.TotalSeconds:0} 秒後にもう一度試します)");

        Console.WriteLine("次のフォルダーの同期を続けます" +
                          $" (定期同期 {context.Settings.PollInterval.TotalSeconds:0} 秒ごと{(dryRun ? "、ドライラン" : "")})。Ctrl+C で止めます。");
        foreach (var folder in context.Folders)
        {
            Console.WriteLine($"  {folder.Name}");
        }
        await service.RunAsync(cancellationToken);
        await context.Provider.DisconnectAsync(CancellationToken.None);
        Console.WriteLine("止めました。");
        return 0;
    }

    /// <summary>設定を読み、同期に使うものを用意する。アプリパスワードが無ければ入力させる</summary>
    private static async Task<SyncSession> OpenSessionAsync(ILogger logger, CancellationToken cancellationToken)
    {
        if (!File.Exists(AppPaths.SettingsFile))
        {
            throw new CommandLineException($"設定ファイルがありません: {AppPaths.SettingsFile}");
        }
        var settings = SettingsStore.Load(AppPaths.SettingsFile);
        if (settings.Validate(requireLocalFolders: false).Count == 0)
        {
            await ImapLogin.EnsurePasswordStoredAsync(settings.Imap, cancellationToken);
        }
        try
        {
            return SyncSession.Open(settings, AppPaths.StateFolder, logger, AppPaths.LegacyStateDatabase);
        }
        catch (SyncSessionException ex)
        {
            var hint = ex.Error switch
            {
                SyncSessionError.InvalidSettings => $"\n({AppPaths.SettingsFile})",
                SyncSessionError.TargetMismatch => "\n状態 DB を別の名前に変えてから同期してください。",
                _ => "",
            };
            throw new CommandLineException(ex.Message + hint);
        }
    }
}

/// <summary>同期の結果をコンソールに表示する</summary>
internal static class ReportPrinter
{
    public static void Print(SyncReport report)
    {
        var prefix = report.DryRun ? "[ドライラン] " : "";
        if (report.Actions.Count == 0)
        {
            Console.WriteLine($"{prefix}変更はありません。");
            return;
        }
        foreach (var action in report.Actions)
        {
            var line = $"  {prefix}{SyncActionText.Describe(action)}";
            if (action.Kind == SyncActionKind.Error)
            {
                Console.Error.WriteLine(line);
            }
            else
            {
                Console.WriteLine(line);
            }
        }
    }
}
