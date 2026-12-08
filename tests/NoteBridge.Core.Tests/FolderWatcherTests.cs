using System.Collections.Concurrent;
using NoteBridge.Core.Local;

namespace NoteBridge.Core.Tests;

public sealed class FolderWatcherTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly ConcurrentQueue<string> _settled = new();
    private readonly FolderWatcher _watcher;

    public FolderWatcherTests()
    {
        _watcher = new FolderWatcher(_folder.Path, name => name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase), TimeSpan.FromMilliseconds(300));
        _watcher.FileSettled += _settled.Enqueue;
        _watcher.Start();
    }

    public void Dispose()
    {
        _watcher.Dispose();
        _folder.Dispose();
    }

    private async Task<List<string>> SettledAfterAsync(TimeSpan wait)
    {
        await Task.Delay(wait);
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

        (await SettledAfterAsync(TimeSpan.FromSeconds(1.5))).Should().Equal("a.txt");
    }

    [Fact]
    public async Task 一時ファイルに書いてから改名する保存は_新しい名前で知らせる()
    {
        await File.WriteAllTextAsync(_folder.File("a.txt"), "元");
        await Task.Delay(800);
        _settled.Clear();

        await File.WriteAllTextAsync(_folder.File("a.txt.tmp~"), "新");
        File.Move(_folder.File("a.txt.tmp~"), _folder.File("a.txt"), overwrite: true);

        (await SettledAfterAsync(TimeSpan.FromSeconds(1.5))).Should().Equal("a.txt");
    }

    [Fact]
    public async Task 対象外のファイルは知らせず_削除は知らせる()
    {
        await File.WriteAllTextAsync(_folder.File("b.docx"), "x");
        await File.WriteAllTextAsync(_folder.File("c.txt"), "x");
        await Task.Delay(800);
        _settled.Clear();

        File.Delete(_folder.File("c.txt"));

        (await SettledAfterAsync(TimeSpan.FromSeconds(1.5))).Should().Equal("c.txt");
    }
}
