using System.Collections.Concurrent;
using NoteBridge.Core.Local;

namespace NoteBridge.Core.Tests;

public sealed class FolderWatcherTests : IDisposable
{
    /// <summary>保存が止んでから知らせるまでの時間。続けざまの保存の間隔 (50 ミリ秒) が PC の負荷で延びても超えないよう、長めにする</summary>
    private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(1);

    private readonly TempFolder _folder = new();
    private readonly ConcurrentQueue<string> _settled = new();
    private readonly FolderWatcher _watcher;

    public FolderWatcherTests()
    {
        _watcher = new FolderWatcher(_folder.Path, name => name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase), Debounce);
        _watcher.FileSettled += _settled.Enqueue;
        _watcher.Start();
    }

    public void Dispose()
    {
        _watcher.Dispose();
        _folder.Dispose();
    }

    /// <summary>知らせが来て、続けて来ないことも分かるまで待つ</summary>
    private async Task<List<string>> SettledAsync()
    {
        await Task.Delay(Debounce + TimeSpan.FromSeconds(1.2));
        return [.. _settled];
    }

    [Fact]
    public async Task 同じファイルへの続けざまの保存は_止んでから1回だけ知らせる()
    {
        for (var i = 0; i < 5; i++)
        {
            await File.WriteAllTextAsync(_folder.File("a.txt"), $"版{i}");
            await Task.Delay(50);
        }

        (await SettledAsync()).Should().Equal("a.txt");
    }

    [Fact]
    public async Task 一時ファイルに書いてから改名する保存は_新しい名前で知らせる()
    {
        await File.WriteAllTextAsync(_folder.File("a.txt"), "元");
        await SettledAsync();
        _settled.Clear();

        await File.WriteAllTextAsync(_folder.File("a.txt.tmp~"), "新");
        File.Move(_folder.File("a.txt.tmp~"), _folder.File("a.txt"), overwrite: true);

        (await SettledAsync()).Should().Equal("a.txt");
    }

    [Fact]
    public async Task 対象外のファイルは知らせず_削除は知らせる()
    {
        await File.WriteAllTextAsync(_folder.File("b.docx"), "x");
        await File.WriteAllTextAsync(_folder.File("c.txt"), "x");
        await SettledAsync();
        _settled.Clear();

        File.Delete(_folder.File("c.txt"));

        (await SettledAsync()).Should().Equal("c.txt");
    }
}
