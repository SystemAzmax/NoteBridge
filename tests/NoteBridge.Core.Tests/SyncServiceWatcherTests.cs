namespace NoteBridge.Core.Tests;

/// <summary>フォルダーの監視が止まったときと、監視を作り直すときのテスト</summary>
public sealed class SyncServiceWatcherTests : SyncServiceTestBase
{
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
    public async Task 定期同期で作り直した監視がすぐに止まり続けても_定期同期のほかには同期せず_ログは1回だけにする()
    {
        var logged = 0;
        _remote.BeforeList = () => RecreateAsync(_syncFolder);

        var (_, stop, running) = Start(pollInterval: TimeSpan.FromSeconds(1.5), logger: new ActionLogger(message =>
        {
            if (message.Contains("保存を検知できません"))
            {
                Interlocked.Increment(ref logged);
            }
        }));
        await WaitUntilAsync(() => _reasons.Count(r => r == "定期同期") == 2, "定期同期を続ける");

        // 監視の続いた時間は、同期を始めてからではなく、作り直した監視ごとに測る
        _reasons.Should().Equal("開始", "定期同期", "定期同期");
        logged.Should().Be(1);

        stop.Cancel();
        await running;
    }

    [Fact]
    public async Task 作り直した監視が続いたら_定期同期の間隔が長くても_次に止まったときにすぐ同期し_またログに残す()
    {
        var logged = 0;
        _remote.BeforeList = () => RecreateAsync(_syncFolder);
        var (service, stop, running) = Start(watcherRestartInterval: TimeSpan.FromSeconds(1.5), logger: new ActionLogger(message =>
        {
            if (message.Contains("保存を検知できません"))
            {
                Interlocked.Increment(ref logged);
            }
        }));
        await WaitUntilAsync(() => _reasons.Contains("開始") && logged == 1, "始めてすぐに監視が止まる");
        _remote.BeforeList = null;
        service.RequestSync("作り直す");
        await WaitUntilAsync(() => _reasons.Contains("作り直す"), "監視を作り直して同期する");

        // 続いている監視は、同期しても作り直さない (作り直すと、次に止まったときに「始めてすぐ」になる)
        await Task.Delay(1700);
        service.RequestSync("続いている");
        await WaitUntilAsync(() => _reasons.Contains("続いている"), "監視が続いたまま同期する");
        _remote.BeforeList = () => RecreateAsync(_syncFolder);
        await RecreateAsync(_syncFolder);

        await WaitUntilAsync(() => _reasons.Contains("監視のやり直し") && logged == 2, "すぐに同期し、作り直した監視が止まったことをログに残す");
        _reasons.Should().Equal("開始", "作り直す", "続いている", "監視のやり直し");

        stop.Cancel();
        await running;
    }

    [Fact]
    public async Task 監視が続いている途中で同期しても_早く止まるのを繰り返している間は_ログを増やさない()
    {
        var logged = 0;
        _remote.BeforeList = () => RecreateAsync(_syncFolder);
        var (service, stop, running) = Start(logger: new ActionLogger(message =>
        {
            if (message.Contains("保存を検知できません"))
            {
                Interlocked.Increment(ref logged);
            }
        }));
        await WaitUntilAsync(() => _reasons.Contains("開始") && logged == 1, "始めてすぐに監視が止まる");
        _remote.BeforeList = null;
        service.RequestSync("作り直す");
        await WaitUntilAsync(() => _reasons.Contains("作り直す"), "監視を作り直して同期する");

        // 監視はまだ続いているが、「続いた」とみなす時間 (1 分) はたっていない
        service.RequestSync("続いている");
        await WaitUntilAsync(() => _reasons.Contains("続いている"), "監視が続いたまま同期する");
        await RecreateAsync(_syncFolder);
        await Task.Delay(500);

        logged.Should().Be(1);
        _reasons.Should().Equal("開始", "作り直す", "続いている");

        stop.Cancel();
        await running;
    }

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
}
