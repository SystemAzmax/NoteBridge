using NoteBridge.Core.Notes;
using NoteBridge.Core.Sync;

namespace NoteBridge.Core.Tests;

public sealed class SyncServiceTests : SyncServiceTestBase
{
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
        _interrupted.Should().BeEmpty("何もしないうちに失敗した");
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
        await WaitUntilAsync(() => _rounds.Any(r => r.Reason.StartsWith("保存を検知")), "保存を検知して、その組を同期する");
        _remoteB.Uuids.Should().ContainSingle();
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
        await WaitUntilAsync(() => _inner.TextOf(uuids[saved]) == saved + "\n保存" && _reasons.Any(r => r.StartsWith("保存を検知")), "保存を検知してメモに反映する");

        _results.First().Report.Of(SyncActionKind.Linked).Should().ContainSingle();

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

    /// <summary>リモートの変化の知らせを、テストから起こす</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 同期の途中で接続が切れても止めても_それまでにしたことを1回だけ知らせる(bool isStopped)
    {
        var uuids = new[] { _inner.SimulateNewNote("a\n1"), _inner.SimulateNewNote("b\n1") };
        var (service, stop, running) = Start();
        await WaitUntilAsync(() => _reasons.Contains("開始"), "ファイルを作る");
        foreach (var uuid in uuids)
        {
            _inner.SimulateEdit(uuid, _inner.TextOf(uuid)!, readOnly: true);
        }
        var reads = 0;
        _inner.BeforeGet = () =>
        {
            if (++reads != 2)
            {
                return;
            }
            if (isStopped)
            {
                stop.Cancel();
                stop.Token.ThrowIfCancellationRequested();
            }
            throw new NoteStoreConnectionException("切断", new IOException(), isAuthenticationFailure: false);
        };

        service.RequestSync("手動");
        await WaitUntilAsync(() => !_interrupted.IsEmpty, "済んだ分を知らせる");

        _interrupted.Single().Report.Actions.Should().ContainSingle().Which.Kind.Should().Be(SyncActionKind.ReadOnlyDetected);
        if (isStopped)
        {
            await running;
            _failures.Should().BeEmpty();
            return;
        }
        await WaitUntilAsync(() => _results.Any(r => r.Report.Of(SyncActionKind.ReadOnlyDetected).Any()), "つながったら、残りを同期する");
        _failures.Should().ContainSingle();
        _results.Concat(_interrupted).SelectMany(r => r.Report.Of(SyncActionKind.ReadOnlyDetected)).Select(a => a.RelativePath).Should().BeEquivalentTo("a.txt", "b.txt");

        stop.Cancel();
        await running;
    }

    [Fact]
    public async Task 組の同期が途中で失敗しても_それまでにしたことをエラーと一緒に知らせる()
    {
        var uuids = new[] { _inner.SimulateNewNote("a\n1"), _inner.SimulateNewNote("b\n1") };
        var (service, stop, running) = Start();
        await WaitUntilAsync(() => _reasons.Contains("開始"), "ファイルを作る");
        foreach (var uuid in uuids)
        {
            _inner.SimulateEdit(uuid, _inner.TextOf(uuid)!, readOnly: true);
        }
        var moved = _syncFolder + " (見えない)";
        var reads = 0;
        _inner.BeforeGet = () =>
        {
            if (++reads == 2)
            {
                // 監視が開いていても名前は変えられる
                Directory.Move(_syncFolder, moved);
            }
        };

        service.RequestSync("手動");
        await WaitUntilAsync(() => _results.Any(r => r.Failure is not null), "フォルダーが見つからないことに気付く");

        var failed = _results.First(r => r.Failure is not null);
        failed.Failure.Should().BeOfType<DirectoryNotFoundException>();
        failed.Report.Actions.Select(a => a.Kind).Should().Equal(SyncActionKind.ReadOnlyDetected, SyncActionKind.Error);
        _interrupted.Should().BeEmpty();

        stop.Cancel();
        await running;
        Directory.Move(moved, _syncFolder);
    }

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
}
