using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NoteBridge.Core.Local;
using NoteBridge.Core.Notes;
using NoteBridge.Core.Resources;
using NoteBridge.Core.State;
using NoteBridge.Core.Sync;

namespace NoteBridge.Core.Tests;

/// <summary>古い版をゴミ箱へ移せないとき (Gmail の設定でゴミ箱を IMAP に表示していないなど) の、メモの更新と削除 (偽の IMAP サーバーで確かめる)</summary>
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
    public async Task ゴミ箱が見つからない間は_何回同期しても版が増えず_見えるようになったら_接続し直したあとに更新する()
    {
        await using var server = new FakeNotesImapServer(trashListed: false);
        using var pair = new SyncedPair(server);
        pair.Write("1");
        (await pair.SyncAsync()).Of(SyncActionKind.CreatedRemote).Should().ContainSingle();
        pair.Write("2");

        for (var i = 0; i < 4; i++)
        {
            (await pair.SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Error)
                .Which.Detail.Should().Be(Strings.ImapTrashNotFound);
            server.NoteCount.Should().Be(1);
        }

        server.TrashListed = true;
        pair.Provider.Reset();
        (await pair.SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.UpdatedRemote);

        (await pair.NoteTextAsync()).Should().Be("2");
        server.TrashCount.Should().Be(1);
    }

    [Fact]
    public async Task ゴミ箱への移動が失敗し続けても_版は2つで止まり_移せるようになったら1つにまとめる()
    {
        await using var server = new FakeNotesImapServer(trashListed: true);
        using var pair = new SyncedPair(server);
        pair.Write("1");
        await pair.SyncAsync();
        pair.Write("2");
        server.MoveFails = true;

        for (var i = 0; i < 5; i++)
        {
            await pair.SyncAsync();
            server.NoteCount.Should().Be(2);
        }

        server.MoveFails = false;
        (await pair.SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Merged);

        (await pair.NoteTextAsync()).Should().Be("2");
        server.TrashCount.Should().Be(1);
        (await pair.SyncAsync()).Actions.Should().BeEmpty();
    }

    [Fact]
    public async Task 競合をiPhoneの内容で終えるときは_新しい版を足さない()
    {
        await using var server = new FakeNotesImapServer(trashListed: true);
        using var pair = new SyncedPair(server);
        pair.Write("1");
        await pair.SyncAsync();
        await pair.Store.UpdateAsync((await pair.Store.ListAsync()).Single(), "iPhone");
        pair.Write("Windows");
        (await pair.SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Conflict);
        server.TakeChanges();

        pair.Write("iPhone");
        (await pair.SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.ConflictResolved);

        server.TakeChanges().Should().BeEmpty();
        (await pair.NoteTextAsync()).Should().Be("iPhone");
        (await pair.SyncAsync()).Actions.Should().BeEmpty();
    }

    /// <summary>1 つのファイル (a.txt) を、偽のサーバーのメモと同期するもの</summary>
    private sealed class SyncedPair : IDisposable
    {
        private readonly TempFolder _root = new();
        private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 8, 14, 20, 0, TimeSpan.FromHours(9)));
        private readonly string _file;
        private readonly SyncStateRepository _state;
        private readonly SyncEngine _engine;

        public SyncedPair(FakeNotesImapServer server)
        {
            var folder = Path.Combine(_root.Path, "Notes");
            Directory.CreateDirectory(folder);
            _file = Path.Combine(folder, "a.txt");
            _state = new SyncStateRepository(Path.Combine(_root.Path, "state.db"));
            Provider = new ImapClientProvider(_ => server.ConnectAsync());
            Store = new ImapNoteStore(Provider, "Notes", "user@example.com", NullLogger.Instance, _time);
            var local = new LocalFolderStore(folder, [".txt"], TextFileFormat.ForNewFile("utf-8", "CRLF"), 10, _time, File.Delete);
            _engine = new SyncEngine(Store, local, _state, new SyncOptions(), NullLogger.Instance, _time);
        }

        public ImapClientProvider Provider { get; }

        public ImapNoteStore Store { get; }

        public void Write(string text) => File.WriteAllText(_file, text, new UTF8Encoding(false));

        /// <summary>1 分たってから同期する (並んだ版を待つ 30 秒を過ぎるように)</summary>
        public Task<SyncReport> SyncAsync()
        {
            _time.Advance(TimeSpan.FromMinutes(1));
            return _engine.SyncOnceAsync(dryRun: false);
        }

        /// <summary>1 つだけあるはずのメモの内容</summary>
        public async Task<string> NoteTextAsync()
        {
            var note = (await Store.ListAsync()).Should().ContainSingle().Which;
            note.OlderUids.Should().BeEmpty();
            return (await Store.GetAsync(note)).Text;
        }

        public void Dispose()
        {
            Provider.Dispose();
            _state.Dispose();
            _root.Dispose();
        }
    }
}
