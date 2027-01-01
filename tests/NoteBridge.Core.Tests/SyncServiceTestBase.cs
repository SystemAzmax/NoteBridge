using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NoteBridge.Core.Local;
using NoteBridge.Core.Notes;
using NoteBridge.Core.State;
using NoteBridge.Core.Sync;

namespace NoteBridge.Core.Tests;

/// <summary><see cref="SyncService"/> のテストの土台 (一時フォルダー、メモの代わり、同期の結果の記録)。時間のかかるテストを並行に流せるよう、テストは複数のクラスに分ける</summary>
public abstract class SyncServiceTestBase : IDisposable
{
    private readonly TempFolder _root = new();
    private protected readonly string _syncFolder;
    private protected readonly InMemoryNoteStore _inner = new();
    private protected readonly FlakyNoteStore _remote;
    private readonly SyncStateRepository _state;
    private readonly LocalFolderStore _local;

    /// <summary>2 組目 (複数の組のテストで使う)</summary>
    private protected readonly string _syncFolderB;
    private protected readonly InMemoryNoteStore _remoteB = new();
    private readonly SyncStateRepository _stateB;

    private protected readonly ConcurrentQueue<string> _reasons = new();
    private protected readonly ConcurrentQueue<(string Reason, string[] Folders)> _rounds = new();
    private protected readonly ConcurrentQueue<SyncFolderResult> _results = new();
    private protected readonly ConcurrentQueue<SyncFolderResult> _interrupted = new();
    private protected readonly ConcurrentQueue<Exception> _failures = new();
    private protected int _resets;

    protected SyncServiceTestBase()
    {
        _syncFolder = Path.Combine(_root.Path, "Notes");
        Directory.CreateDirectory(_syncFolder);
        _remote = new FlakyNoteStore(_inner);
        _state = new SyncStateRepository(Path.Combine(_root.Path, "state.db"));
        _local = new LocalFolderStore(_syncFolder, [".txt"], TextFileFormat.ForNewFile("utf-8", "CRLF"), 10, retireHistoryFile: File.Delete);

        _syncFolderB = Path.Combine(_root.Path, "Work");
        Directory.CreateDirectory(_syncFolderB);
        _stateB = new SyncStateRepository(Path.Combine(_root.Path, "stateB.db"));
    }

    public void Dispose()
    {
        _state.Dispose();
        _stateB.Dispose();
        _root.Dispose();
    }

    /// <param name="debounce">保存の検知とリモートの変化の知らせが止んでから同期するまでの時間 (既定 200 ミリ秒)</param>
    /// <param name="withFolderB">2 組目 (Work ⇔ 別のメモのフォルダー) も同期する</param>
    /// <param name="pollInterval">定期同期の間隔 (既定 1 時間。テストの間は起きない)</param>
    /// <param name="watcherRestartInterval">監視がこれより早く止まったら、すぐには同期しない (既定 1 分)</param>
    private protected (SyncService Service, CancellationTokenSource Stop, Task Running) Start(IRemoteChangeWatcher? remoteWatcher = null, TimeSpan? debounce = null,
        bool withFolderB = false, TimeSpan? pollInterval = null, TimeSpan? watcherRestartInterval = null, ILogger? logger = null)
    {
        var folders = new List<SyncServiceFolder>
        {
            new("A", new SyncEngine(_remote, _local, _state, new SyncOptions(), NullLogger.Instance), _local, remoteWatcher),
        };
        if (withFolderB)
        {
            var localB = new LocalFolderStore(_syncFolderB, [".txt"], TextFileFormat.ForNewFile("utf-8", "CRLF"), 10, retireHistoryFile: File.Delete);
            folders.Add(new SyncServiceFolder("B", new SyncEngine(_remoteB, localB, _stateB, new SyncOptions(), NullLogger.Instance), localB));
        }
        var options = new SyncServiceOptions(pollInterval ?? TimeSpan.FromHours(1), debounce ?? TimeSpan.FromMilliseconds(200), DryRun: false)
        {
            InitialBackoff = TimeSpan.FromMilliseconds(100),
            DeferredRetryInterval = TimeSpan.FromMilliseconds(100),
            WatcherRestartInterval = watcherRestartInterval ?? TimeSpan.FromMinutes(1),
        };
        var service = new SyncService(folders, options, () => Interlocked.Increment(ref _resets), logger ?? NullLogger.Instance);
        service.FolderSynced += result => _results.Enqueue(result);
        service.FolderInterrupted += result => _interrupted.Enqueue(result);
        service.SyncCompleted += (reason, results) =>
        {
            _rounds.Enqueue((reason, results.Select(r => r.Folder.Name).ToArray()));
            _reasons.Enqueue(reason);
        };
        service.SyncFailed += (ex, _) => _failures.Enqueue(ex);
        var stop = new CancellationTokenSource();
        var running = Task.Run(() => service.RunAsync(stop.Token));
        return (service, stop, running);
    }

    private protected static async Task WaitUntilAsync(Func<bool> condition, string because)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(50);
        }
        condition().Should().BeTrue(because);
    }

    /// <summary>フォルダーを消して、同じ名前で作り直す (監視はエラーで止まる)</summary>
    private protected static async Task RecreateAsync(string path)
    {
        Directory.Delete(path, recursive: true);
        await WaitUntilAsync(() => TryCreateDirectory(path), "フォルダーが戻る");
    }

    /// <summary>フォルダーを作る。監視が前のフォルダーを手放す前で作れなければ false (まだ待つ)</summary>
    private protected static bool TryCreateDirectory(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            return Directory.Exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>決めた回数だけ接続の失敗を起こす</summary>
    private protected sealed class FlakyNoteStore(IMailNoteStore inner) : IMailNoteStore
    {
        public int FailuresLeft { get; set; }

        /// <summary>一覧を取る前に待つ (ファイルの一覧を取るより前)</summary>
        public Func<Task>? BeforeList { get; set; }

        /// <summary>本文を読む前に待つ (時間のかかる同期を作るため)</summary>
        public Func<Task>? BeforeGet { get; set; }

        public async Task<IReadOnlyList<RemoteNoteInfo>> ListAsync(CancellationToken cancellationToken = default)
        {
            if (BeforeList is { } wait)
            {
                await wait();
            }
            if (FailuresLeft > 0)
            {
                FailuresLeft--;
                throw new NoteStoreConnectionException("IMAP の接続が切れました。", new IOException("切断"), isAuthenticationFailure: false);
            }
            return await inner.ListAsync(cancellationToken);
        }

        public async Task<NoteContent> GetAsync(RemoteNoteInfo note, CancellationToken cancellationToken = default)
        {
            if (BeforeGet is { } wait)
            {
                await wait();
            }
            return await inner.GetAsync(note, cancellationToken);
        }

        public Task<RemoteNoteInfo> CreateAsync(string text, CancellationToken cancellationToken = default) => inner.CreateAsync(text, cancellationToken);

        public Task<RemoteNoteInfo> UpdateAsync(RemoteNoteInfo note, string text, CancellationToken cancellationToken = default) => inner.UpdateAsync(note, text, cancellationToken);

        public Task<RemoteNoteInfo> KeepVersionAsync(RemoteNoteInfo note, uint uid, CancellationToken cancellationToken = default) => inner.KeepVersionAsync(note, uid, cancellationToken);

        public Task TrashAsync(RemoteNoteInfo note, CancellationToken cancellationToken = default) => inner.TrashAsync(note, cancellationToken);
    }
}
