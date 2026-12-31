using System.Collections.Concurrent;
using NoteBridge.Core.Local;

namespace NoteBridge.Core.Tests;

/// <summary>
/// 保存を検知するテスト。PC の負荷で結果が変わらないように、イベントが届いたことを確かめてから、時計を手で進める
/// </summary>
public sealed class FolderWatcherTests : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(1);

    private readonly TempFolder _folder = new();
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.FromHours(9)));
    private readonly ConcurrentQueue<string> _settled = new();
    private readonly FolderWatcher _watcher;

    public FolderWatcherTests()
    {
        _watcher = new FolderWatcher(_folder.Path, name => name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase), Debounce, _time);
        _watcher.FileSettled += _settled.Enqueue;
    }

    public void Dispose()
    {
        _watcher.Dispose();
        _folder.Dispose();
    }

    /// <summary>ファイルを変え、対象のファイルへのイベントが届いて、待ち時間を測り始める (測り直す) まで待つ</summary>
    private async Task ChangeAsync(Action change)
    {
        var starts = _time.TimerStarts;
        change();
        for (var i = 0; i < 200 && _time.TimerStarts == starts; i++)
        {
            await Task.Delay(50);
        }
        _time.TimerStarts.Should().BeGreaterThan(starts, "イベントが届いて、待ち時間を測り始める");
    }

    [Fact]
    public async Task 同じファイルへの続けざまの保存は_待ち時間より長く続いても_止んでから1回だけ知らせる()
    {
        _watcher.Start();

        // 保存の間隔 (0.6 秒) は待ち時間 (1 秒) より短く、続く時間 (3 秒) は待ち時間より長い
        for (var i = 0; i < 5; i++)
        {
            await ChangeAsync(() => File.WriteAllText(_folder.File("a.txt"), $"版{i}"));
            _time.Advance(TimeSpan.FromSeconds(0.6));
            _settled.Should().BeEmpty("保存が続いている間は知らせない");
        }

        _time.Advance(Debounce);
        _settled.Should().Equal("a.txt");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task 一時ファイルに書いてから改名する保存は_新しい名前で知らせる(bool overwrite)
    {
        if (overwrite)
        {
            File.WriteAllText(_folder.File("a.txt"), "元");
        }
        _watcher.Start();

        await ChangeAsync(() =>
        {
            File.WriteAllText(_folder.File("a.txt.tmp~"), "新");
            File.Move(_folder.File("a.txt.tmp~"), _folder.File("a.txt"), overwrite);
        });

        _time.Advance(Debounce);
        _settled.Should().Equal("a.txt");
    }

    [Fact]
    public async Task 対象外のファイルは知らせず_削除は知らせる()
    {
        File.WriteAllText(_folder.File("c.txt"), "x");
        _watcher.Start();

        await ChangeAsync(() =>
        {
            File.WriteAllText(_folder.File("b.docx"), "x");
            File.Delete(_folder.File("c.txt"));
        });

        _time.Advance(Debounce);
        _settled.Should().Equal("c.txt");
    }
}
