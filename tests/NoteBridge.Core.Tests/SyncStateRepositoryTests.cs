using NoteBridge.Core.State;

namespace NoteBridge.Core.Tests;

public sealed class SyncStateRepositoryTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _folder.Dispose();
    }

    [Fact]
    public void 保存した対応付けを読み直せ_同じUUIDは上書きする()
    {
        var path = _folder.File("state.db");
        var syncedAt = new DateTimeOffset(2026, 12, 8, 5, 0, 0, TimeSpan.Zero);
        using (var repository = new SyncStateRepository(path))
        {
            repository.Save(new SyncEntry { NoteUuid = "A", RelativePath = "a.txt", ImapUid = 10, UidValidity = 70, BaseHash = "b", LocalHash = "l", RemoteHash = "r", LastSyncedAt = syncedAt });
            repository.Save(new SyncEntry { NoteUuid = "B", RelativePath = "b.txt" });
            repository.Save(new SyncEntry
            {
                NoteUuid = "A", RelativePath = "a2.txt", ImapUid = uint.MaxValue, UidValidity = 70, BaseHash = "b2",
                IsReadOnly = true, MissingCount = 1, ConflictLocalHash = "cl", ConflictRemoteHash = "cr", LastSyncedAt = syncedAt,
            });
        }

        using var reopened = new SyncStateRepository(path);
        var entries = reopened.GetAll();

        entries.Should().HaveCount(2);
        var a = entries.Single(e => e.NoteUuid == "A");
        a.RelativePath.Should().Be("a2.txt");
        a.ImapUid.Should().Be(uint.MaxValue);
        a.UidValidity.Should().Be(70);
        a.BaseHash.Should().Be("b2");
        a.LocalHash.Should().BeNull();
        a.IsReadOnly.Should().BeTrue();
        a.IsDeleted.Should().BeFalse();
        a.MissingCount.Should().Be(1);
        a.IsInConflict.Should().BeTrue();
        a.ConflictRemoteHash.Should().Be("cr");
        a.LastSyncedAt.Should().Be(syncedAt);
        entries.Single(e => e.NoteUuid == "B").ImapUid.Should().BeNull();
    }

    [Fact]
    public void 前の形式のDBには版が並び始めた時刻の列を足し_書いた値を読み直せる()
    {
        var path = _folder.File("state.db");
        using (var old = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            old.Open();
            using var command = old.CreateCommand();
            command.CommandText = """
                CREATE TABLE SyncEntries (
                    NoteUuid TEXT NOT NULL PRIMARY KEY, RelativePath TEXT NOT NULL, ImapUid INTEGER NULL, UidValidity INTEGER NULL,
                    BaseHash TEXT NULL, LocalHash TEXT NULL, RemoteHash TEXT NULL, LastSyncedAt TEXT NULL,
                    IsDeleted INTEGER NOT NULL DEFAULT 0, IsReadOnly INTEGER NOT NULL DEFAULT 0, MissingCount INTEGER NOT NULL DEFAULT 0,
                    ConflictLocalHash TEXT NULL, ConflictRemoteHash TEXT NULL);
                INSERT INTO SyncEntries (NoteUuid, RelativePath) VALUES ('A', 'a.txt');
                """;
            command.ExecuteNonQuery();
        }

        var since = new DateTimeOffset(2026, 12, 8, 8, 30, 0, TimeSpan.Zero);
        using (var repository = new SyncStateRepository(path))
        {
            var entry = repository.GetAll().Single();
            entry.MultipleVersionsSince.Should().BeNull();
            entry.MultipleVersionsSince = since;
            repository.Save(entry);
        }

        using var reopened = new SyncStateRepository(path);
        reopened.GetAll().Single().MultipleVersionsSince.Should().Be(since);
    }

    [Fact]
    public void 消すと対応付けもメタ情報も無くなる()
    {
        using var repository = new SyncStateRepository(_folder.File("state.db"));
        repository.Save(new SyncEntry { NoteUuid = "A", RelativePath = "a.txt" });
        repository.SetMeta(SyncStateRepository.SyncTargetKey, "対象");

        repository.Clear();

        repository.GetAll().Should().BeEmpty();
        repository.GetMeta(SyncStateRepository.SyncTargetKey).Should().BeNull();
    }

    [Fact]
    public void メタ情報は無ければnullで_書いた値を読み直せる()
    {
        var path = _folder.File("state.db");
        using (var repository = new SyncStateRepository(path))
        {
            repository.GetMeta(SyncStateRepository.SyncTargetKey).Should().BeNull();
            repository.SetMeta(SyncStateRepository.SyncTargetKey, "一");
            repository.SetMeta(SyncStateRepository.SyncTargetKey, "二");
        }

        using var reopened = new SyncStateRepository(path);
        reopened.GetMeta(SyncStateRepository.SyncTargetKey).Should().Be("二");
    }
}
