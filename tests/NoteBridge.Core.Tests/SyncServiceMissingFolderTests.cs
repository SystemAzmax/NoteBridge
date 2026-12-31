namespace NoteBridge.Core.Tests;

/// <summary>同期フォルダーが見えないときと、見えるようになったときのテスト</summary>
public sealed class SyncServiceMissingFolderTests : SyncServiceTestBase
{
    [Fact]
    public async Task 見つからなくなったフォルダーは_見えるようになったら_定期同期を待たずに同期して_保存も検知する()
    {
        var (_, stop, running) = Start(watcherRestartInterval: TimeSpan.FromMilliseconds(500));
        await WaitUntilAsync(() => _reasons.Contains("開始"), "開始時に同期する");
        await Task.Delay(600);
        Directory.Delete(_syncFolder);
        await WaitUntilAsync(() => _results.LastOrDefault()?.Failure is DirectoryNotFoundException, "監視が止まり、フォルダーが見つからないことに気付く");

        // 見えない間は、同期を試さない
        await Task.Delay(1200);
        _reasons.Should().Equal("開始", "監視のやり直し");

        await WaitUntilAsync(() => TryCreateDirectory(_syncFolder), "フォルダーが戻る");
        await WaitUntilAsync(() => _reasons.Contains("フォルダーを検出"), "見えるようになったら同期する");
        _results.Last().Failure.Should().BeNull();
        await File.WriteAllTextAsync(Path.Combine(_syncFolder, "a.txt"), "a");
        await WaitUntilAsync(() => _inner.Uuids.Count == 1, "監視し直して、保存を検知する");

        stop.Cancel();
        await running;
    }

    [Fact]
    public async Task 行き先の無いジャンクションのフォルダーは_行き先が見えるようになってから同期する()
    {
        var target = _syncFolder + " (行き先)";
        Directory.Delete(_syncFolder);
        Directory.CreateDirectory(target);
        TempFolder.CreateJunction(_syncFolder, target);
        Directory.Delete(target);
        var (_, stop, running) = Start(watcherRestartInterval: TimeSpan.FromMilliseconds(300));
        await WaitUntilAsync(() => _reasons.Contains("開始"), "開始時の同期は、フォルダーが見つからずに失敗する");

        await Task.Delay(1200);
        _reasons.Should().Equal("開始");

        Directory.CreateDirectory(target);
        await WaitUntilAsync(() => _reasons.Contains("フォルダーを検出"), "見えるようになったら同期する");
        _results.Last().Failure.Should().BeNull();

        stop.Cancel();
        await running;
    }

    [Fact]
    public async Task 複数の組のフォルダーが見つからないときは_見えるようになった組だけを同期する()
    {
        Directory.Delete(_syncFolder);
        Directory.Delete(_syncFolderB);
        var (_, stop, running) = Start(withFolderB: true, watcherRestartInterval: TimeSpan.FromMilliseconds(300));
        await WaitUntilAsync(() => _reasons.Contains("開始"), "開始時の同期は、フォルダーが見つからずに失敗する");

        Directory.CreateDirectory(_syncFolderB);
        await WaitUntilAsync(() => _reasons.Contains("フォルダーを検出"), "見えるようになったら同期する");
        _rounds.Single(r => r.Reason == "フォルダーを検出").Folders.Should().Equal("B");

        stop.Cancel();
        await running;
    }

    [Fact]
    public async Task フォルダーが見えないときは_ほかの理由で失敗しても_見えるようになったら同期する()
    {
        Directory.Delete(_syncFolder);
        // メモの一覧は、ファイルの一覧より先に取る
        _remote.BeforeList = () => throw new InvalidOperationException("メモのフォルダーがない");
        var (_, stop, running) = Start(watcherRestartInterval: TimeSpan.FromMilliseconds(300));
        await WaitUntilAsync(() => _reasons.Contains("開始"), "開始時の同期は失敗する");
        _results.Single().Failure.Should().BeOfType<InvalidOperationException>();

        _remote.BeforeList = null;
        Directory.CreateDirectory(_syncFolder);
        await WaitUntilAsync(() => _reasons.Contains("フォルダーを検出"), "見えるようになったら同期する");
        _results.Last().Failure.Should().BeNull();

        stop.Cancel();
        await running;
    }

    [Fact]
    public async Task 同期の途中で見えなくなったフォルダーが_失敗を調べるときには戻っていても_定期同期を待たずに同期する()
    {
        var lists = 0;
        _remote.BeforeList = () => Interlocked.Increment(ref lists) == 1 ? throw new DirectoryNotFoundException("一時的に見えない") : Task.CompletedTask;
        var (_, stop, running) = Start(watcherRestartInterval: TimeSpan.FromMilliseconds(300));

        await WaitUntilAsync(() => _reasons.Contains("フォルダーを検出"), "見えているので、すぐに同期し直す");
        _reasons.Should().Equal("開始", "フォルダーを検出");
        _results.Last().Failure.Should().BeNull();

        stop.Cancel();
        await running;
    }

    [Fact]
    public async Task 止めている間にフォルダーが見えるようになっても_再開したときに1回だけ同期する()
    {
        Directory.Delete(_syncFolder);
        var (service, stop, running) = Start(watcherRestartInterval: TimeSpan.FromMilliseconds(300));
        await WaitUntilAsync(() => _reasons.Contains("開始"), "開始時の同期は、フォルダーが見つからずに失敗する");
        stop.Cancel();
        await running;
        Directory.CreateDirectory(_syncFolder);
        await Task.Delay(1000);

        // 一時停止からの再開と同じに、同じ SyncService をもう一度動かす
        using var stopAgain = new CancellationTokenSource();
        var runningAgain = Task.Run(() => service.RunAsync(stopAgain.Token));
        await WaitUntilAsync(() => _reasons.Count >= 2, "再開して同期する");
        await Task.Delay(1000);
        _reasons.Should().Equal("開始", "開始");

        stopAgain.Cancel();
        await runningAgain;
    }

    [Fact]
    public async Task 見えるようになったフォルダーをほかのきっかけで同期したら_もう一度は同期しない()
    {
        Directory.Delete(_syncFolder);
        var (service, stop, running) = Start(watcherRestartInterval: TimeSpan.FromSeconds(1.5));
        await WaitUntilAsync(() => _reasons.Contains("開始"), "開始時の同期は、フォルダーが見つからずに失敗する");
        Directory.CreateDirectory(_syncFolder);
        service.RequestSync("手動");
        await WaitUntilAsync(() => _reasons.Contains("手動"), "手動で同期する");
        _results.Last().Failure.Should().BeNull();

        await Task.Delay(2000);
        _reasons.Should().Equal("開始", "手動");

        stop.Cancel();
        await running;
    }
}
