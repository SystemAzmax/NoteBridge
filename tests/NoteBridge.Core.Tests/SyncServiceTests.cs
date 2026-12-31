using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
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

    /// <summary>2 組目 (複数の組のテストで使う)</summary>
    private readonly string _syncFolderB;
    private readonly InMemoryNoteStore _remoteB = new();
    private readonly SyncStateRepository _stateB;

    private readonly ConcurrentQueue<string> _reasons = new();
    private readonly ConcurrentQueue<(string Reason, string[] Folders)> _rounds = new();
    private readonly ConcurrentQueue<SyncFolderResult> _results = new();
    private readonly ConcurrentQueue<Exception> _failures = new();
    private int _resets;

    public SyncServiceTests()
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
    private (SyncService Service, CancellationTokenSource Stop, Task Running) Start(IRemoteChangeWatcher? remoteWatcher = null, TimeSpan? debounce = null,
        bool withFolderB = false, TimeSpan? pollInterval = null, ILogger? logger = null)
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
        };
        var service = new SyncService(folders, options, () => Interlocked.Increment(ref _resets), logger ?? NullLogger.Instance);
        service.FolderSynced += result => _results.Enqueue(result);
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

    private static async Task WaitUntilAsync(Func<bool> condition, string because)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(50);
        }
        condition().Should().BeTrue(because);
    }

    /// <summary>ファイルの内容。同期が書いている途中で読めなければ null (まだ待つ)</summary>
    private static string? TryReadAllText(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (IOException)
        {
            return null;
        }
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
        await WaitUntilAsync(() => TryReadAllText(Path.Combine(_syncFolder, "a.txt")) == "a\r\n2", "メモの変更をファイルに反映する");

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

    [Fact]
    public async Task フォルダーが見つからない組があっても_ほかの組を同期し_見えるようになったら同期して保存も検知する()
    {
        var away = _syncFolderB + " (外した)";
        Directory.Move(_syncFolderB, away);
        await File.WriteAllTextAsync(Path.Combine(_syncFolder, "a.txt"), "a");
        var (service, stop, running) = Start(withFolderB: true);
        await WaitUntilAsync(() => _rounds.Count == 1, "開始時に同期する");
        _inner.Uuids.Should().ContainSingle();
        _results.Single(r => r.Folder.Name == "B").Failure.Should().BeOfType<DirectoryNotFoundException>();

        // 見えるようになった
        Directory.Move(away, _syncFolderB);
        service.RequestSync("手動");
        await WaitUntilAsync(() => _rounds.Count == 2, "手動で同期する");
        _results.Last(r => r.Folder.Name == "B").Failure.Should().BeNull();
        await File.WriteAllTextAsync(Path.Combine(_syncFolderB, "b.txt"), "b");
        await WaitUntilAsync(() => _remoteB.Uuids.Count == 1, "保存を検知してメモを作る");

        // もう一度見えなくなり、戻った
        Directory.Move(_syncFolderB, away);
        var rounds = _rounds.Count;
        service.RequestSync("手動");
        await WaitUntilAsync(() => _rounds.Count > rounds && _results.Last(r => r.Folder.Name == "B").Failure is not null, "見つからないことに気付く");
        Directory.CreateDirectory(_syncFolderB);
        File.Copy(Path.Combine(away, "b.txt"), Path.Combine(_syncFolderB, "b.txt"));
        rounds = _rounds.Count;
        service.RequestSync("手動");
        await WaitUntilAsync(() => _rounds.Count > rounds && _results.Last(r => r.Folder.Name == "B").Failure is null, "見えるようになったら同期する");
        await File.WriteAllTextAsync(Path.Combine(_syncFolderB, "c.txt"), "c");
        await WaitUntilAsync(() => _remoteB.Uuids.Count == 2, "監視し直して、保存を検知する");

        stop.Cancel();
        await running;
    }

    [Fact]
    public void 失敗したあとの待ち時間は_続けて失敗するたびに倍にし_認証の失敗は上限まで待つ()
    {
        var options = new SyncServiceOptions(TimeSpan.FromMinutes(1), TimeSpan.Zero, DryRun: false)
        {
            InitialBackoff = TimeSpan.FromSeconds(5),
            MaxBackoff = TimeSpan.FromSeconds(30),
        };
        var disconnected = new NoteStoreConnectionException("切断", new IOException(), isAuthenticationFailure: false);
        var authentication = new NoteStoreConnectionException("認証", new IOException(), isAuthenticationFailure: true);

        Enumerable.Range(1, 5).Select(i => options.WaitAfter(disconnected, i).TotalSeconds).Should().Equal(5, 10, 20, 30, 30);
        options.WaitAfter(disconnected, int.MaxValue).TotalSeconds.Should().Be(30);
        options.WaitAfter(authentication, 1).TotalSeconds.Should().Be(30);
    }

    [Fact]
    public async Task リモートの変化の知らせが止んでから1回だけ同期し_止めると待つ処理も止まる()
    {
        // 知らせの間隔 (50 ミリ秒) が PC の負荷で延びても、待ち時間を超えないよう長めにする
        var watcher = new FakeRemoteChangeWatcher();
        var (_, stop, running) = Start(watcher, debounce: TimeSpan.FromSeconds(1));
        await WaitUntilAsync(() => _reasons.Contains("開始") && watcher.IsRunning, "開始時に同期し、リモートの変化を待ち始める");

        // iPhone で新しいメモを作り、入力中に数秒ごとに版を足す (知らせが続けて来る)
        _inner.SimulateNewNote("iPhone のメモ\n1");
        for (var i = 0; i < 5; i++)
        {
            watcher.RaiseChanged();
            await Task.Delay(50);
        }
        await WaitUntilAsync(() => File.Exists(Path.Combine(_syncFolder, "iPhone のメモ.txt")), "知らせで同期してファイルを作る");

        // 知らせが止んでから 1 回だけ同期する (待ち時間は保存の検知と同じ)
        await Task.Delay(TimeSpan.FromSeconds(2));
        _reasons.Count(r => r == "メモの変更を検知").Should().Be(1);

        stop.Cancel();
        await running;
        watcher.IsRunning.Should().BeFalse("同期を止めたら、リモートの変化を待つ処理も止める");
    }

    [Fact]
    public async Task 保存を検知した組だけを同期し_手動の同期はすべての組を同期する()
    {
        var (service, stop, running) = Start(withFolderB: true);
        await WaitUntilAsync(() => _reasons.Contains("開始"), "開始時に同期する");
        _rounds.Single(r => r.Reason == "開始").Folders.Should().Equal("A", "B");

        // 2 組目で保存 → 2 組目のメモの置き場所にだけメモができる
        await File.WriteAllTextAsync(Path.Combine(_syncFolderB, "b.txt"), "b");
        await WaitUntilAsync(() => _remoteB.Uuids.Count == 1, "保存を検知して、その組のメモを作る");
        _inner.Uuids.Should().BeEmpty();
        _rounds.Single(r => r.Reason.StartsWith("保存を検知")).Folders.Should().Equal("B");

        service.RequestSync("手動");
        await WaitUntilAsync(() => _reasons.Contains("手動"), "手動で同期する");
        _rounds.Single(r => r.Reason == "手動").Folders.Should().Equal("A", "B");

        stop.Cancel();
        await running;
    }

    [Fact]
    public async Task 組のフォルダーが見つからなくても_ほかの組の同期は続ける()
    {
        Directory.Delete(_syncFolder);

        var (_, stop, running) = Start(withFolderB: true);
        await WaitUntilAsync(() => _reasons.Contains("開始"), "開始時に同期する");
        var failed = _results.Single(r => r.Folder.Name == "A");
        failed.Failure.Should().BeOfType<DirectoryNotFoundException>();
        failed.Report.HasErrors.Should().BeTrue();

        await File.WriteAllTextAsync(Path.Combine(_syncFolderB, "b.txt"), "b");
        await WaitUntilAsync(() => _remoteB.Uuids.Count == 1, "ほかの組は同期を続ける");
        _failures.Should().BeEmpty("組だけの失敗では、接続の失敗として待たない");
        _resets.Should().Be(0);

        stop.Cancel();
        await running;
    }

    [Fact]
    public async Task 時間のかかる同期の途中でも_同期で書いたファイルを保存とみなさない()
    {
        for (var i = 1; i <= 4; i++)
        {
            _inner.SimulateNewNote($"メモ{i}");
        }
        // 1 件ずつの処理に、保存を検知してから同期するまでの時間 (100 ミリ秒) より長くかかる
        _remote.BeforeGet = () => Task.Delay(300);

        var (service, stop, running) = Start(debounce: TimeSpan.FromMilliseconds(100));
        await WaitUntilAsync(() => _reasons.Contains("開始"), "ファイルを作る");
        foreach (var uuid in _inner.Uuids.ToList())
        {
            _inner.SimulateEdit(uuid, _inner.TextOf(uuid) + "\n編集");
        }
        service.RequestSync("手動");
        await WaitUntilAsync(() => _reasons.Contains("手動"), "ファイルを書き換える");

        await Task.Delay(1000);
        _reasons.Should().Equal("開始", "手動");
        Directory.GetFiles(_syncFolder).Should().HaveCount(4).And.OnlyContain(p => File.ReadAllText(p).Contains("\r\n編集"));

        stop.Cancel();
        await running;
    }

    [Theory]
    [InlineData("対応付ける")]
    [InlineData("作る")]
    public async Task 同期の途中で利用者が保存したファイルは_同期で書いたり対応付けたりしたあとでも_保存を検知する(string saved)
    {
        var uuids = new[] { "対応付ける", "作る", "最後" }.ToDictionary(title => title, title => _inner.SimulateNewNote(title));
        await File.WriteAllTextAsync(Path.Combine(_syncFolder, "対応付ける.txt"), "対応付ける");
        var reads = 0;
        _inner.BeforeGet = () =>
        {
            if (++reads == 3)
            {
                File.WriteAllText(Path.Combine(_syncFolder, saved + ".txt"), saved + "\r\n保存");
            }
        };

        var (_, stop, running) = Start();
        await WaitUntilAsync(() => _inner.TextOf(uuids[saved]) == saved + "\n保存", "保存を検知してメモに反映する");

        _results.First().Report.Of(SyncActionKind.Linked).Should().ContainSingle();
        _reasons.Should().Contain(r => r.StartsWith("保存を検知"));

        stop.Cancel();
        await running;
    }

    [Fact]
    public async Task 監視がエラーで止まっても_次の同期の前に作り直して_保存を検知する()
    {
        var uuid = _inner.SimulateNewNote("a");
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (service, stop, running) = Start(withFolderB: true, logger: new ActionLogger(message =>
        {
            if (message.Contains("保存を検知できません"))
            {
                stopped.TrySetResult();
            }
        }));
        await WaitUntilAsync(() => _rounds.Count == 1, "開始時に同期する");

        // 1 組目を同期している間に、2 組目のフォルダーが消えて戻る。2 組目の同期は成功するので、監視が止まったことは同期の結果では分からない
        var syncing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _inner.SimulateEdit(uuid, "a\n編集");
        _remote.BeforeGet = () =>
        {
            syncing.TrySetResult();
            return resume.Task;
        };
        service.RequestSync("手動");
        await syncing.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await RecreateAsync(_syncFolderB);
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5));
        resume.SetResult();
        await WaitUntilAsync(() => _rounds.Any(r => r.Reason == "手動"), "手動で同期する");
        _results.Should().OnlyContain(r => r.Failure == null);

        await File.WriteAllTextAsync(Path.Combine(_syncFolderB, "b.txt"), "b");
        await WaitUntilAsync(() => _remoteB.Uuids.Count == 1, "監視し直して、保存を検知する");

        stop.Cancel();
        await running;
    }

    [Fact]
    public async Task 監視が始めてすぐに止まり続けても_待たずに同期を繰り返さない()
    {
        // 監視を始めたあと、同期のたびに、フォルダーが消えて戻る。変更の通知に対応していない場所で、監視を始めるたびに止まるのと同じ
        _remote.BeforeList = () => RecreateAsync(_syncFolder);

        var (service, stop, running) = Start();
        await WaitUntilAsync(() => _reasons.Contains("開始"), "開始時に同期する");
        await Task.Delay(1500);
        _reasons.Should().Equal("開始");

        // 止まらなくなれば、次の同期で作り直した監視が、保存を検知する
        _remote.BeforeList = null;
        service.RequestSync("手動");
        await WaitUntilAsync(() => _reasons.Contains("手動"), "手動で同期する");
        await File.WriteAllTextAsync(Path.Combine(_syncFolder, "a.txt"), "a");
        await WaitUntilAsync(() => _inner.Uuids.Count == 1, "保存を検知する");

        stop.Cancel();
        await running;
    }

    [Fact]
    public async Task 続いていた監視が止まったら_定期同期を待たずに同期して_監視を始め直す()
    {
        var (_, stop, running) = Start(pollInterval: TimeSpan.FromSeconds(2));
        await WaitUntilAsync(() => _reasons.Contains("定期同期"), "定期同期の間隔より長く、監視が続く");

        await RecreateAsync(_syncFolder);

        await WaitUntilAsync(() => _reasons.Contains("監視のやり直し"), "監視が止まったことに気付く");
        _failures.Should().BeEmpty();

        stop.Cancel();
        await running;
    }

    [Fact]
    public async Task フォルダーが見えるようになった同期の途中の保存も_検知する()
    {
        var away = _syncFolder + " (外した)";
        Directory.Move(_syncFolder, away);
        _inner.SimulateNewNote("a");
        var (service, stop, running) = Start();
        await WaitUntilAsync(() => _reasons.Contains("開始"), "開始時の同期は、フォルダーが見つからずに失敗する");

        // メモを読むのは、ファイルの一覧を取ったあと。ここで保存したファイルは、この同期では見つからない
        Directory.Move(away, _syncFolder);
        _remote.BeforeGet = () => File.WriteAllTextAsync(Path.Combine(_syncFolder, "途中.txt"), "途中");
        service.RequestSync("手動");
        await WaitUntilAsync(() => _reasons.Contains("手動"), "手動で同期する");

        await WaitUntilAsync(() => _inner.Uuids.Count == 2, "保存を検知してメモを作る");

        stop.Cancel();
        await running;
    }

    [Fact]
    public async Task 保存の検知を待つ間にほかの同期で済んだファイルは_検知しても同期し直さない()
    {
        // 保存を検知してから同期するまでの時間 (1.5 秒) より前に、手動の同期が済む
        var (service, stop, running) = Start(debounce: TimeSpan.FromSeconds(1.5));
        await WaitUntilAsync(() => _reasons.Contains("開始"), "開始時に同期する");
        _inner.SimulateNewNote("対応付ける");
        await File.WriteAllTextAsync(Path.Combine(_syncFolder, "対応付ける.txt"), "対応付ける");
        await File.WriteAllTextAsync(Path.Combine(_syncFolder, "メモを作る.txt"), "メモを作る");
        service.RequestSync("手動");
        await WaitUntilAsync(() => _reasons.Contains("手動"), "手動で同期する");
        _results.Last().Report.Actions.Select(a => a.Kind).Should().BeEquivalentTo([SyncActionKind.Linked, SyncActionKind.CreatedRemote]);

        await Task.Delay(TimeSpan.FromSeconds(2.5));
        _reasons.Should().Equal("開始", "手動");

        stop.Cancel();
        await running;
    }

    /// <summary>フォルダーを消して、同じ名前で作り直す (監視はエラーで止まる)</summary>
    private static async Task RecreateAsync(string path)
    {
        Directory.Delete(path, recursive: true);
        await WaitUntilAsync(() => TryCreateDirectory(path), "フォルダーが戻る");
    }

    /// <summary>フォルダーを作る。監視が前のフォルダーを手放す前で作れなければ false (まだ待つ)</summary>
    private static bool TryCreateDirectory(string path)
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

    /// <summary>リモートの変化の知らせを、テストから起こす</summary>
    private sealed class FakeRemoteChangeWatcher : IRemoteChangeWatcher
    {
        private volatile bool _isRunning;

        public event Action? Changed;

        public bool IsRunning => _isRunning;

        public void RaiseChanged() => Changed?.Invoke();

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            _isRunning = true;
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                _isRunning = false;
            }
        }
    }

    /// <summary>決めた回数だけ接続の失敗を起こす</summary>
    private sealed class FlakyNoteStore(IMailNoteStore inner) : IMailNoteStore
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

        public Task TrashAsync(RemoteNoteInfo note, CancellationToken cancellationToken = default) => inner.TrashAsync(note, cancellationToken);
    }
}
