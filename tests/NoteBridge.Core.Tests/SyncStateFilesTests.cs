using Microsoft.Extensions.Logging.Abstractions;
using NoteBridge.Core.State;

namespace NoteBridge.Core.Tests;

public sealed class SyncStateFilesTests : IDisposable
{
    private const string TargetA = @"c:\notes|xxxx@gmail.com@imap.gmail.com:993/notes/windows";
    private const string TargetB = @"d:\work|xxxx@gmail.com@imap.gmail.com:993/notes/work";

    private readonly TempFolder _root = new();
    private readonly string _legacy;
    private readonly string _stateFolder;

    public SyncStateFilesTests()
    {
        _legacy = Path.Combine(_root.Path, "state.db");
        _stateFolder = Path.Combine(_root.Path, "state");
    }

    public void Dispose() => _root.Dispose();

    private void CreateLegacy(string? target, string uuid = "UUID-1")
    {
        using var state = new SyncStateRepository(_legacy);
        state.Save(new SyncEntry { NoteUuid = uuid, RelativePath = "a.txt", BaseHash = "hash" });
        if (target is not null)
        {
            state.SetMeta(SyncStateRepository.SyncTargetKey, target);
        }
    }

    [Fact]
    public void 組ごとの状態DBの場所は_同期対象で決まる()
    {
        var a = SyncStateFiles.PathFor(_stateFolder, TargetA);

        a.Should().Be(SyncStateFiles.PathFor(_stateFolder, TargetA));
        a.Should().NotBe(SyncStateFiles.PathFor(_stateFolder, TargetB));
        Path.GetDirectoryName(a).Should().Be(_stateFolder);
        Path.GetFileName(a).Should().MatchRegex("^[0-9a-f]{16}\\.db$");
    }

    [Fact]
    public void 前の形式の状態DBを_同じ同期対象の組の場所へ移す()
    {
        CreateLegacy(TargetA);

        var moved = SyncStateFiles.MigrateLegacy(_legacy, _stateFolder, [TargetB, TargetA], NullLogger.Instance);

        moved.Should().Be(SyncStateFiles.PathFor(_stateFolder, TargetA));
        File.Exists(_legacy).Should().BeFalse();
        using var state = new SyncStateRepository(moved!);
        state.GetAll().Should().ContainSingle().Which.NoteUuid.Should().Be("UUID-1");
        state.GetMeta(SyncStateRepository.SyncTargetKey).Should().Be(TargetA);
    }

    [Fact]
    public void 同期対象がどの組とも違う_または記録が無ければ_移さない()
    {
        CreateLegacy(TargetB);
        SyncStateFiles.MigrateLegacy(_legacy, _stateFolder, [TargetA], NullLogger.Instance).Should().BeNull();
        File.Exists(_legacy).Should().BeTrue("ほかの組の状態を使わないよう、そのまま残す");

        File.Delete(_legacy);
        CreateLegacy(target: null);
        SyncStateFiles.MigrateLegacy(_legacy, _stateFolder, [TargetA], NullLogger.Instance).Should().BeNull();
        File.Exists(_legacy).Should().BeTrue();
    }

    [Fact]
    public void 移す先にもう状態DBがあれば_上書きしない()
    {
        var destination = SyncStateFiles.PathFor(_stateFolder, TargetA);
        using (var current = new SyncStateRepository(destination))
        {
            current.Save(new SyncEntry { NoteUuid = "UUID-NEW", RelativePath = "b.txt" });
        }
        CreateLegacy(TargetA);

        SyncStateFiles.MigrateLegacy(_legacy, _stateFolder, [TargetA], NullLogger.Instance).Should().BeNull();

        File.Exists(_legacy).Should().BeTrue();
        using var state = new SyncStateRepository(destination);
        state.GetAll().Should().ContainSingle().Which.NoteUuid.Should().Be("UUID-NEW");
    }

    [Fact]
    public void 前の形式の状態DBが無ければ何もしない()
    {
        SyncStateFiles.MigrateLegacy(_legacy, _stateFolder, [TargetA], NullLogger.Instance).Should().BeNull();
        Directory.Exists(_stateFolder).Should().BeFalse();
    }
}
