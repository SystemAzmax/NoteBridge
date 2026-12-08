using Microsoft.Extensions.Logging;
using NoteBridge.Core;
using NoteBridge.Core.Credentials;
using NoteBridge.Core.Local;
using NoteBridge.Core.Notes;
using NoteBridge.Core.State;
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

        using var context = await SyncContext.OpenAsync(logger, cancellationToken);
        var dryRun = args.Has("--dry-run") || context.Settings.DryRun;

        if (context.IsFirstSync && !dryRun)
        {
            // 初回の同期は、ドライランの結果を見せて確認を取る (開発指示書 7 章)
            if (Console.IsInputRedirected)
            {
                throw new CommandLineException("初回の同期は確認が必要です。コンソールから実行してください。");
            }
            Console.WriteLine("初回の同期です。まず、することを表示します (まだ何も書き込みません)。");
            var plan = await context.Engine.SyncOnceAsync(dryRun: true, cancellationToken);
            ReportPrinter.Print(plan);
            Console.Write("この内容で同期しますか？ [y/N]: ");
            if (!string.Equals(Console.ReadLine()?.Trim(), "y", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine("同期しませんでした。");
                return 1;
            }
        }

        var report = await context.Engine.SyncOnceAsync(dryRun, cancellationToken);
        ReportPrinter.Print(report);
        if (!dryRun)
        {
            context.MarkSynced();
        }
        await context.Provider.DisconnectAsync(CancellationToken.None);
        return report.HasErrors ? 2 : 0;
    }

    public async Task<int> WatchAsync(IEnumerable<string> rawArgs, CancellationToken cancellationToken)
    {
        var args = CommandArgs.Parse(rawArgs, [], ["--dry-run"]);
        using var context = await SyncContext.OpenAsync(logger, cancellationToken);
        var dryRun = args.Has("--dry-run") || context.Settings.DryRun;
        if (context.IsFirstSync && !dryRun)
        {
            throw new CommandLineException("初回の同期がまだです。先に notebridge sync --once で、内容を確かめて同期してください。");
        }

        var service = new SyncService(context.Engine, context.Local, SyncServiceOptions.From(context.Settings, dryRun), context.Provider.Reset, logger);
        service.SyncCompleted += (reason, report) =>
        {
            if (report.Actions.Count > 0)
            {
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] 同期しました ({reason})");
                ReportPrinter.Print(report);
            }
            if (!report.DryRun)
            {
                context.MarkSynced();
            }
        };
        service.SyncFailed += (ex, wait) =>
            Console.Error.WriteLine($"[{DateTime.Now:HH:mm:ss}] 同期に失敗しました: {ex.Message} ({wait.TotalSeconds:0} 秒後にもう一度試します)");

        Console.WriteLine($"{context.Settings.LocalFolder} と {context.Settings.Imap.Folder} の同期を続けます" +
                          $" (定期同期 {context.Settings.PollInterval.TotalSeconds:0} 秒ごと{(dryRun ? "、ドライラン" : "")})。Ctrl+C で止めます。");
        await service.RunAsync(cancellationToken);
        await context.Provider.DisconnectAsync(CancellationToken.None);
        Console.WriteLine("止めました。");
        return 0;
    }

    /// <summary>同期に使うものをまとめて用意する</summary>
    private sealed class SyncContext : IDisposable
    {
        private readonly SyncLock _lock;
        private readonly SyncStateRepository _state;
        private readonly string _target;

        private SyncContext(NoteBridgeSettings settings, SyncLock syncLock, SyncStateRepository state, string target, bool isFirstSync,
            ImapClientProvider provider, LocalFolderStore local, SyncEngine engine)
        {
            Settings = settings;
            _lock = syncLock;
            _state = state;
            _target = target;
            IsFirstSync = isFirstSync;
            Provider = provider;
            Local = local;
            Engine = engine;
        }

        public NoteBridgeSettings Settings { get; }

        public bool IsFirstSync { get; private set; }

        public ImapClientProvider Provider { get; }

        public LocalFolderStore Local { get; }

        public SyncEngine Engine { get; }

        public static async Task<SyncContext> OpenAsync(ILogger logger, CancellationToken cancellationToken)
        {
            if (!File.Exists(AppPaths.SettingsFile))
            {
                throw new CommandLineException($"設定ファイルがありません: {AppPaths.SettingsFile}");
            }
            var settings = SettingsStore.Load(AppPaths.SettingsFile);
            var errors = settings.Validate();
            if (errors.Count > 0)
            {
                throw new CommandLineException($"設定に問題があります ({AppPaths.SettingsFile}):\n  " + string.Join("\n  ", errors));
            }

            var syncLock = SyncLock.TryAcquire()
                ?? throw new CommandLineException("ほかの NoteBridge が同期しています。そちらを止めてから実行してください。");
            SyncStateRepository? state = null;
            ImapClientProvider? provider = null;
            try
            {
                state = new SyncStateRepository(AppPaths.StateDatabase);
                var target = settings.DescribeSyncTarget();
                var savedTarget = state.GetMeta(SyncStateRepository.SyncTargetKey);
                if (savedTarget is not null && savedTarget != target)
                {
                    throw new CommandLineException(
                        $"状態 DB ({AppPaths.StateDatabase}) は別の同期対象のものです。\n  状態 DB: {savedTarget}\n  設定    : {target}\n" +
                        "設定を戻すか、状態 DB を別の名前に変えてから同期してください。");
                }
                var isFirstSync = savedTarget is null && state.GetAll().Count == 0;

                await ImapLogin.EnsurePasswordStoredAsync(settings.Imap, cancellationToken);
                var targetName = WindowsCredentialStore.ImapTargetName(settings.Imap);
                provider = new ImapClientProvider(settings.Imap, () => WindowsCredentialStore.Read(targetName)
                    ?? throw new InvalidOperationException("アプリパスワードが資格情報マネージャーにありません。"));
                var store = new ImapNoteStore(provider, settings.Imap.Folder, settings.Imap.UserName, logger);
                var local = new LocalFolderStore(settings.LocalFolder, settings.Extensions,
                    TextFileFormat.ForNewFile(settings.NewFileEncoding, settings.NewFileNewLine), settings.HistoryGenerations);
                var engine = new SyncEngine(store, local, state, SyncOptions.From(settings), logger);
                return new SyncContext(settings, syncLock, state, target, isFirstSync, provider, local, engine);
            }
            catch
            {
                provider?.Dispose();
                state?.Dispose();
                syncLock.Dispose();
                throw;
            }
        }

        /// <summary>同期が成り立ったので、状態 DB に同期対象を記録する</summary>
        public void MarkSynced()
        {
            if (IsFirstSync || _state.GetMeta(SyncStateRepository.SyncTargetKey) is null)
            {
                _state.SetMeta(SyncStateRepository.SyncTargetKey, _target);
                IsFirstSync = false;
            }
        }

        public void Dispose()
        {
            Provider.Dispose();
            _state.Dispose();
            _lock.Dispose();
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
            var target = action.RelativePath ?? action.Title ?? action.NoteUuid ?? "";
            var detail = action.Detail is null ? "" : $" ({action.Detail})";
            var line = $"  {prefix}{Label(action.Kind)}: {target}{detail}";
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

    private static string Label(SyncActionKind kind) => kind switch
    {
        SyncActionKind.UpdatedRemote => "ファイル → メモ",
        SyncActionKind.UpdatedLocal => "メモ → ファイル",
        SyncActionKind.CreatedRemote => "新しいメモを作成",
        SyncActionKind.CreatedLocal => "新しいファイルを作成",
        SyncActionKind.Linked => "同じ内容のファイルとメモを対応付け",
        SyncActionKind.Merged => "両方で同じ変更",
        SyncActionKind.Conflict => "競合 (メモの内容を競合ファイルに保存)",
        SyncActionKind.ConflictResolved => "競合を解消 (ファイルの内容でメモを更新)",
        SyncActionKind.Renamed => "改名",
        SyncActionKind.DeletedLocal => "メモが削除されたのでファイルを .notebridge/trash へ移動",
        SyncActionKind.DeletedRemote => "ファイルが削除されたのでメモをゴミ箱へ移動",
        SyncActionKind.LocalDeleteNotPropagated => "ファイルが削除された (メモは残し、以後同期しない)",
        SyncActionKind.RemoteMissing => "メモが見当たらない (次も無ければ削除とみなす)",
        SyncActionKind.ReadOnlySkipped => "読み取り専用のメモなので反映しない",
        SyncActionKind.EmptyNoteSkipped => "本文が空のメモなのでまだファイルを作らない",
        SyncActionKind.Deferred => "次の同期に回す",
        SyncActionKind.Error => "失敗",
        _ => kind.ToString(),
    };
}
