using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NoteBridge.Core.Local;
using NoteBridge.Core.Notes;
using NoteBridge.Core.Resources;
using NoteBridge.Core.State;
using NoteBridge.Core.Sync;

namespace NoteBridge.Core.Tests;

/// <summary>Gmail の設定でゴミ箱を IMAP に表示していないときの、メモの更新と削除 (偽の IMAP サーバーで確かめる)</summary>
public sealed class ImapNoteStoreTrashTests
{
    [Fact]
    public async Task ゴミ箱が一覧にあれば_新しい版を足して_古い版をゴミ箱へ移す()
    {
        await using var server = new FakeNotesImapServer(trashListed: true);
        using var client = await server.ConnectAsync();
        var store = new ImapNoteStore(client, "Notes", "user@example.com", NullLogger.Instance);
        var note = await store.CreateAsync("1");
        server.TakeChanges();

        var updated = await store.UpdateAsync(note, "2");

        server.TakeChanges().Should().Equal("APPEND", "UID MOVE");
        (await store.ListAsync()).Should().ContainSingle().Which.Uid.Should().Be(updated.Uid);
        (await store.GetAsync(updated)).Text.Should().Be("2");
        server.TrashCount.Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ゴミ箱が一覧に無ければ_接続したときにあっても_何も変えずにエラーにする(bool listedWhenConnected)
    {
        await using var server = new FakeNotesImapServer(listedWhenConnected);
        using var client = await server.ConnectAsync();
        var store = new ImapNoteStore(client, "Notes", "user@example.com", NullLogger.Instance);
        var note = await store.CreateAsync("1");
        server.TakeChanges();
        server.TrashListed = false;

        await store.Invoking(s => s.UpdateAsync(note, "2")).Should().ThrowAsync<InvalidOperationException>().WithMessage(Strings.ImapTrashNotFound);
        await store.Invoking(s => s.TrashAsync(note)).Should().ThrowAsync<InvalidOperationException>().WithMessage(Strings.ImapTrashNotFound);

        server.TakeChanges().Should().BeEmpty();
        server.NoteCount.Should().Be(1);
    }

    [Fact]
    public async Task ゴミ箱が見つからない間は_何回同期しても版が増えず_見えるようになったら_接続したままで更新する()
    {
        using var root = new TempFolder();
        var folder = Path.Combine(root.Path, "Notes");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "a.txt");
        await using var server = new FakeNotesImapServer(trashListed: false);
        using var client = await server.ConnectAsync();
        using var state = new SyncStateRepository(Path.Combine(root.Path, "state.db"));
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 12, 8, 14, 20, 0, TimeSpan.FromHours(9)));
        var store = new ImapNoteStore(client, "Notes", "user@example.com", NullLogger.Instance, time);
        var local = new LocalFolderStore(folder, [".txt"], TextFileFormat.ForNewFile("utf-8", "CRLF"), 10, time, File.Delete);
        var engine = new SyncEngine(store, local, state, new SyncOptions(), NullLogger.Instance, time);
        File.WriteAllText(file, "1", new UTF8Encoding(false));
        (await engine.SyncOnceAsync(dryRun: false)).Of(SyncActionKind.CreatedRemote).Should().ContainSingle();
        File.WriteAllText(file, "2", new UTF8Encoding(false));

        for (var i = 0; i < 4; i++)
        {
            time.Advance(TimeSpan.FromMinutes(1));
            (await engine.SyncOnceAsync(dryRun: false)).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Error)
                .Which.Detail.Should().Be(Strings.ImapTrashNotFound);
            server.NoteCount.Should().Be(1);
        }

        server.TrashListed = true;
        (await engine.SyncOnceAsync(dryRun: false)).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.UpdatedRemote);

        var note = (await store.ListAsync()).Should().ContainSingle().Which;
        (await store.GetAsync(note)).Text.Should().Be("2");
        server.TrashCount.Should().Be(1);
    }
}
