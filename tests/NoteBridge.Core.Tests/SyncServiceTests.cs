using System.Collections.Concurrent;
using Microsoft.Extensions.Logging.Abstractions;
using NoteBridge.Core.Local;
using NoteBridge.Core.Notes;
using NoteBridge.Core.State;
using NoteBridge.Core.Sync;

namespace NoteBridge.Core.Tests;

public sealed class SyncServiceTests : IDisposable
{
    private readonly TempFolder _root = new();
    private readonly string _syncFolder;
    private readonly InMemoryNoteStore _inner = new();
    private readonly FlakyNoteStore _remote;
    private readonly SyncStateRepository _state;
    private readonly LocalFolderStore _local;
    private readonly ConcurrentQueue<string> _reasons = new();
    private readonly ConcurrentQueue<Exception> _failures = new();
    private int _resets;

    public SyncServiceTests()
    {
        _syncFolder = Path.Combine(_root.Path, "Notes");
        Directory.CreateDirectory(_syncFolder);
        _remote = new FlakyNoteStore(_inner);
        _state = new SyncStateRepository(Path.Combine(_root.Path, "state.db"));
        _local = new LocalFolderStore(_syncFolder, [".txt"], TextFileFormat.ForNewFile("utf-8", "CRLF"), 10, retireHistoryFile: File.Delete);
    }

    public void Dispose()
    {
        _state.Dispose();
        _root.Dispose();
    }

    private (SyncService Service, CancellationTokenSource Stop, Task Running) Start()
    {
        var engine = new SyncEngine(_remote, _local, _state, new SyncOptions(), NullLogger.Instance);
        var options = new SyncServiceOptions(TimeSpan.FromHours(1), TimeSpan.FromMilliseconds(200), DryRun: false)
        {
            InitialBackoff = TimeSpan.FromMilliseconds(100),
            DeferredRetryInterval = TimeSpan.FromMilliseconds(100),
        };
        var service = new SyncService(engine, _local, options, () => Interlocked.Increment(ref _resets), NullLogger.Instance);
        service.SyncCompleted += (reason, _) => _reasons.Enqueue(reason);
        service.SyncFailed += (ex, _) => _failures.Enqueue(ex);
        var stop = new CancellationTokenSource();
        var running = Task.Run(() => service.RunAsync(stop.Token));
        return (service, stop, running);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string because)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(50);
        }
        condition().Should().BeTrue(because);
    }

    [Fact]
    public async Task 保存を検知して同期し_同期で書いたファイルのイベントでは同期しない()
    {
        var (service, stop, running) = Start();
        await WaitUntilAsync(() => _reasons.Contains("開始"), "開始時に同期する");

        // Windows で保存 → メモができる
        await File.WriteAllTextAsync(Path.Combine(_syncFolder, "a.txt"), "a\r\n1");
        await WaitUntilAsync(() => _inner.Uuids.Count == 1, "保存を検知してメモを作る");
        var uuid = _inner.Uuids.Single();

        // iPhone で編集 → 手動の同期でファイルに反映される
        _inner.SimulateEdit(uuid, "a\n2");
        service.RequestSync("手動");
        await WaitUntilAsync(() => File.ReadAllText(Path.Combine(_syncFolder, "a.txt")) == "a\r\n2", "メモの変更をファイルに反映する");

        // 同期で書いたファイルの監視イベントでは、同期し直さない
        await Task.Delay(1000);
        _reasons.Count(r => r.StartsWith("保存を検知")).Should().Be(1);

        stop.Cancel();
        await running;
    }

    [Fact]
    public async Task 接続に失敗したら接続を捨てて待ち_つながったら同期する()
    {
        await File.WriteAllTextAsync(Path.Combine(_syncFolder, "a.txt"), "a");
        _remote.FailuresLeft = 2;

        var (_, stop, running) = Start();
        await WaitUntilAsync(() => _inner.Uuids.Count == 1, "接続が戻ったら同期する");

        _failures.Should().HaveCount(2).And.AllBeOfType<NoteStoreConnectionException>();
        _resets.Should().Be(2);

        stop.Cancel();
        await running;
    }

    /// <summary>決めた回数だけ接続の失敗を起こす</summary>
    private sealed class FlakyNoteStore(IMailNoteStore inner) : IMailNoteStore
    {
        public int FailuresLeft { get; set; }

        public Task<IReadOnlyList<RemoteNoteInfo>> ListAsync(CancellationToken cancellationToken = default)
        {
            if (FailuresLeft > 0)
            {
                FailuresLeft--;
                throw new NoteStoreConnectionException("IMAP の接続が切れました。", new IOException("切断"), isAuthenticationFailure: false);
            }
            return inner.ListAsync(cancellationToken);
        }

        public Task<NoteContent> GetAsync(RemoteNoteInfo note, CancellationToken cancellationToken = default) => inner.GetAsync(note, cancellationToken);

        public Task<RemoteNoteInfo> CreateAsync(string text, CancellationToken cancellationToken = default) => inner.CreateAsync(text, cancellationToken);

        public Task<RemoteNoteInfo> UpdateAsync(RemoteNoteInfo note, string text, CancellationToken cancellationToken = default) => inner.UpdateAsync(note, text, cancellationToken);

        public Task TrashAsync(RemoteNoteInfo note, CancellationToken cancellationToken = default) => inner.TrashAsync(note, cancellationToken);
    }
}
