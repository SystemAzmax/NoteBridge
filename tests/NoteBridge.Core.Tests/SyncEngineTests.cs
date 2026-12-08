using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NoteBridge.Core.Local;
using NoteBridge.Core.State;
using NoteBridge.Core.Sync;

namespace NoteBridge.Core.Tests;

public sealed class SyncEngineTests : IDisposable
{
    private readonly TempFolder _root = new();
    private readonly string _syncFolder;
    private readonly InMemoryNoteStore _remote = new();
    private readonly SyncStateRepository _state;
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 8, 14, 20, 0, TimeSpan.FromHours(9)));

    public SyncEngineTests()
    {
        _syncFolder = Path.Combine(_root.Path, "Notes");
        Directory.CreateDirectory(_syncFolder);
        _state = new SyncStateRepository(Path.Combine(_root.Path, "state.db"));
    }

    public void Dispose()
    {
        _state.Dispose();
        _root.Dispose();
    }

    private SyncEngine CreateEngine(bool propagateLocalDeletes = false)
    {
        var local = new LocalFolderStore(_syncFolder, [".txt", ".md"], TextFileFormat.ForNewFile("utf-8", "CRLF"), 10, _time,
            path => File.Delete(path));
        return new SyncEngine(_remote, local, _state, new SyncOptions(".txt", propagateLocalDeletes), NullLogger.Instance, _time);
    }

    private async Task<SyncReport> SyncAsync(bool dryRun = false, bool propagateLocalDeletes = false)
    {
        var report = await CreateEngine(propagateLocalDeletes).SyncOnceAsync(dryRun);
        report.HasErrors.Should().BeFalse(string.Join("\n", report.Of(SyncActionKind.Error).Select(a => a.Detail)));
        _time.Advance(TimeSpan.FromMinutes(1));
        return report;
    }

    private string LocalPath(string name) => Path.Combine(_syncFolder, name);

    private void WriteLocal(string name, string text) => File.WriteAllText(LocalPath(name), text, new UTF8Encoding(false));

    private string ReadLocal(string name) => File.ReadAllText(LocalPath(name));

    private string UuidOf(string name) => _state.GetAll().Single(e => e.RelativePath == name).NoteUuid;

    private string[] LocalFiles() => Directory.GetFiles(_syncFolder).Select(p => Path.GetFileName(p)).Order(StringComparer.Ordinal).ToArray();

    // ---- 新規作成 (6.4) ----

    [Fact]
    public async Task 新しいファイルからメモを作り_次の同期では何もしない()
    {
        WriteLocal("買い物.txt", "買い物\r\n牛乳\r\n");

        var first = await SyncAsync();
        var second = await SyncAsync();

        first.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.CreatedRemote && a.Title == "買い物");
        _remote.TextOf(UuidOf("買い物.txt")).Should().Be("買い物\n牛乳");
        second.Actions.Should().BeEmpty();
        _remote.UpdateCount.Should().Be(0);
    }

    [Fact]
    public async Task 一行目が空のファイルはファイル名を一行目に入れてメモを作り_ファイルも同じ内容にする()
    {
        WriteLocal("無題のメモ.txt", "\r\n本文\r\n");

        await SyncAsync();

        _remote.TextOf(UuidOf("無題のメモ.txt")).Should().Be("無題のメモ\n\n本文");
        ReadLocal("無題のメモ.txt").Should().Be("無題のメモ\r\n\r\n本文\r\n");
        (await SyncAsync()).Actions.Should().BeEmpty();
    }

    [Fact]
    public async Task 新しいメモからタイトルの名前でファイルを作る()
    {
        _remote.SimulateNewNote("予定: 12/8\n会議");
        _remote.SimulateNewNote("予定: 12/8\n別のメモ");

        await SyncAsync();

        LocalFiles().Should().Equal("予定： 12／8 (2).txt", "予定： 12／8.txt");
        File.ReadAllBytes(LocalPath("予定： 12／8.txt")).Should().Equal(Encoding.UTF8.GetBytes("予定: 12/8\r\n会議\r\n"));
    }

    [Fact]
    public async Task 本文が空のメモからはファイルを作らず_内容が入ってから作る()
    {
        var uuid = _remote.SimulateNewNote("");

        var first = await SyncAsync();
        _remote.SimulateEdit(uuid, "新しいメモ");
        await SyncAsync();

        first.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.EmptyNoteSkipped);
        LocalFiles().Should().Equal("新しいメモ.txt");
    }

    [Fact]
    public async Task 同じ内容のファイルとメモは新しく作らずに対応付ける()
    {
        WriteLocal("既存.txt", "既存のメモ\r\n内容\r\n");
        var uuid = _remote.SimulateNewNote("既存のメモ\n内容");

        var report = await SyncAsync();

        report.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Linked);
        UuidOf("既存.txt").Should().Be(uuid);
        _remote.Uuids.Should().ContainSingle();
        LocalFiles().Should().Equal("既存.txt");
    }

    // ---- 3-way 比較 (6.5) ----

    [Fact]
    public async Task 両方とも変わっていなければ何もせず_メモの本文も読まない()
    {
        WriteLocal("a.txt", "a");
        await SyncAsync();
        var gets = _remote.GetCount;

        var report = await SyncAsync();

        report.Actions.Should().BeEmpty();
        _remote.GetCount.Should().Be(gets);
    }

    [Fact]
    public async Task ファイルだけが変わればメモに反映し_古い版はゴミ箱へ移す()
    {
        WriteLocal("a.txt", "タイトル\r\n版1");
        await SyncAsync();
        var uuid = UuidOf("a.txt");

        WriteLocal("a.txt", "タイトル\r\n版2");
        var report = await SyncAsync();

        report.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.UpdatedRemote);
        _remote.TextOf(uuid).Should().Be("タイトル\n版2");
        _remote.Trash.Should().ContainSingle(t => t.Text == "タイトル\n版1");
        (await SyncAsync()).Actions.Should().BeEmpty();
    }

    [Fact]
    public async Task メモだけが変わればファイルに反映し_元の文字コードと改行を保ち_前の内容を履歴に残す()
    {
        File.WriteAllBytes(LocalPath("sjis.txt"), TextFileFormat.ShiftJis.GetBytes("タイトル\n版1\n"));
        await SyncAsync();
        var uuid = UuidOf("sjis.txt");

        _remote.SimulateEdit(uuid, "タイトル\n版2 ①");
        var report = await SyncAsync();

        report.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.UpdatedLocal);
        File.ReadAllBytes(LocalPath("sjis.txt")).Should().Equal(TextFileFormat.ShiftJis.GetBytes("タイトル\n版2 ①\n"));
        Directory.GetFiles(Path.Combine(_syncFolder, ".notebridge", "history")).Should().ContainSingle();
        (await SyncAsync()).Actions.Should().BeEmpty();
    }

    [Fact]
    public async Task 両方が同じ内容に変わっていれば基準を更新するだけ()
    {
        WriteLocal("a.txt", "a\r\n1");
        await SyncAsync();
        var uuid = UuidOf("a.txt");

        WriteLocal("a.txt", "a\r\n2");
        _remote.SimulateEdit(uuid, "a\n2");
        var report = await SyncAsync();

        report.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Merged);
        _remote.UpdateCount.Should().Be(0);
        (await SyncAsync()).Actions.Should().BeEmpty();
    }

    [Fact]
    public async Task 競合したらメモの内容を競合ファイルに保存し_ファイルを保存し直すまで同期を止める()
    {
        WriteLocal("メモ.md", "メモ\r\n元");
        await SyncAsync();
        var uuid = UuidOf("メモ.md");

        // 両方で別々に編集する
        WriteLocal("メモ.md", "メモ\r\nWindows で編集");
        _remote.SimulateEdit(uuid, "メモ\niPhone で編集");
        var conflict = await SyncAsync();

        conflict.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Conflict);
        ReadLocal("メモ.md").Should().Be("メモ\r\nWindows で編集");
        ReadLocal("メモ (iPhone 競合 2026-12-08 1421).md").Should().Be("メモ\r\niPhone で編集");
        _remote.TextOf(uuid).Should().Be("メモ\niPhone で編集");

        // ファイルがそのままなら何もしない (競合ファイルも同期しない)
        (await SyncAsync()).Actions.Should().BeEmpty();

        // 止めている間に iPhone でまた編集されたら、競合ファイルをもう 1 つ作る
        _remote.SimulateEdit(uuid, "メモ\niPhone で再編集");
        var again = await SyncAsync();
        again.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Conflict);
        ReadLocal("メモ (iPhone 競合 2026-12-08 1423).md").Should().Be("メモ\r\niPhone で再編集");
        _remote.TextOf(uuid).Should().Be("メモ\niPhone で再編集");

        // ファイルを直して保存したら、その内容でメモを更新して競合を終える
        WriteLocal("メモ.md", "メモ\r\n両方をまとめた");
        var resolved = await SyncAsync();
        resolved.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.ConflictResolved);
        _remote.TextOf(uuid).Should().Be("メモ\n両方をまとめた");

        // 以後は普通に同期する
        _remote.SimulateEdit(uuid, "メモ\niPhone で追記");
        await SyncAsync();
        ReadLocal("メモ.md").Should().Be("メモ\r\niPhone で追記");
        _remote.Uuids.Should().ContainSingle();
    }

    // ---- 改名と削除 (6.6) ----

    [Fact]
    public async Task ファイルの改名は対応付けを移すだけで_メモを作り直さない()
    {
        WriteLocal("旧.txt", "内容");
        await SyncAsync();
        var uuid = UuidOf("旧.txt");

        File.Move(LocalPath("旧.txt"), LocalPath("新.txt"));
        var report = await SyncAsync();

        report.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Renamed);
        UuidOf("新.txt").Should().Be(uuid);
        _remote.Uuids.Should().ContainSingle();
        _remote.Trash.Should().BeEmpty();
    }

    [Fact]
    public async Task メモが続けて2回見当たらなければ削除とみなしてファイルをtrashへ移す()
    {
        WriteLocal("a.txt", "a");
        await SyncAsync();
        _remote.SimulateDelete(UuidOf("a.txt"));

        var first = await SyncAsync();
        first.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.RemoteMissing);
        File.Exists(LocalPath("a.txt")).Should().BeTrue();

        var second = await SyncAsync();
        second.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.DeletedLocal);
        File.Exists(LocalPath("a.txt")).Should().BeFalse();
        File.ReadAllText(Path.Combine(_syncFolder, ".notebridge", "trash", "a.txt")).Should().Be("a");
        (await SyncAsync()).Actions.Should().BeEmpty();
    }

    [Fact]
    public async Task 一度見当たらなくても次に見つかれば削除しない()
    {
        WriteLocal("a.txt", "a");
        await SyncAsync();
        var uuid = UuidOf("a.txt");

        _remote.Hide(uuid);
        var missing = await SyncAsync();
        _remote.Unhide(uuid);
        var found = await SyncAsync();

        missing.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.RemoteMissing);
        found.Actions.Should().BeEmpty();
        _state.GetAll().Single().MissingCount.Should().Be(0);
        File.Exists(LocalPath("a.txt")).Should().BeTrue();
    }

    [Fact]
    public async Task iPhoneの編集の途中で古い版が残っていても同じメモとして扱う()
    {
        WriteLocal("a.txt", "a\r\n1");
        await SyncAsync();
        var uuid = UuidOf("a.txt");

        _remote.SimulateEditInProgress(uuid, "a\n2");
        await SyncAsync();

        ReadLocal("a.txt").Should().Be("a\r\n2");
        LocalFiles().Should().Equal("a.txt");
    }

    [Fact]
    public async Task ファイルを削除しても既定ではメモを残し_ファイルもメモも作り直さない()
    {
        WriteLocal("a.txt", "a");
        await SyncAsync();
        var uuid = UuidOf("a.txt");

        File.Delete(LocalPath("a.txt"));
        var report = await SyncAsync();
        _remote.SimulateEdit(uuid, "a\niPhone で編集");

        report.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.LocalDeleteNotPropagated);
        (await SyncAsync()).Actions.Should().BeEmpty();
        _remote.TextOf(uuid).Should().NotBeNull();
        LocalFiles().Should().BeEmpty();
    }

    [Fact]
    public async Task 削除を反映する設定ならメモをゴミ箱へ移す()
    {
        WriteLocal("a.txt", "a");
        await SyncAsync();
        var uuid = UuidOf("a.txt");

        File.Delete(LocalPath("a.txt"));
        var report = await SyncAsync(propagateLocalDeletes: true);

        report.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.DeletedRemote);
        _remote.TextOf(uuid).Should().BeNull();
        _remote.Trash.Should().ContainSingle(t => t.Uuid == uuid);
    }

    // ---- 読み取り専用のメモ (6.7) ----

    [Fact]
    public async Task 画像入りのメモは読み取り専用のファイルにし_ファイルの変更はメモに反映しない()
    {
        var uuid = _remote.SimulateNewNote("写真\n説明", readOnly: true);
        await SyncAsync();
        File.GetAttributes(LocalPath("写真.txt")).Should().HaveFlag(FileAttributes.ReadOnly);

        File.SetAttributes(LocalPath("写真.txt"), FileAttributes.Normal);
        WriteLocal("写真.txt", "写真\r\nWindows で編集");
        var report = await SyncAsync();

        report.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.ReadOnlySkipped);
        _remote.TextOf(uuid).Should().Be("写真\n説明");
        _remote.UpdateCount.Should().Be(0);
    }

    [Fact]
    public async Task 読み取り専用のメモでもiPhoneの変更はファイルに反映する()
    {
        var uuid = _remote.SimulateNewNote("写真\n説明", readOnly: true);
        await SyncAsync();

        _remote.SimulateEdit(uuid, "写真\n説明を直した");
        await SyncAsync();

        ReadLocal("写真.txt").Should().Be("写真\r\n説明を直した\r\n");
        File.GetAttributes(LocalPath("写真.txt")).Should().HaveFlag(FileAttributes.ReadOnly);
    }

    // ---- 安全性と耐障害性 ----

    [Fact]
    public async Task ドライランでは何も書き込まずにすることを報告する()
    {
        WriteLocal("a.txt", "\r\nファイル");
        _remote.SimulateNewNote("メモ");

        var report = await SyncAsync(dryRun: true);

        report.DryRun.Should().BeTrue();
        report.Actions.Select(a => a.Kind).Should().BeEquivalentTo([SyncActionKind.CreatedRemote, SyncActionKind.CreatedLocal]);
        report.Actions.Should().Contain(a => a.Kind == SyncActionKind.CreatedLocal && a.RelativePath == "メモ.txt");
        LocalFiles().Should().Equal("a.txt");
        ReadLocal("a.txt").Should().Be("\r\nファイル");
        _remote.Uuids.Should().ContainSingle();
        _state.GetAll().Should().BeEmpty();
    }

    [Fact]
    public async Task 更新の直前にiPhoneで編集されたら上書きせずに次の同期に回す()
    {
        WriteLocal("a.txt", "a\r\n1");
        await SyncAsync();
        var uuid = UuidOf("a.txt");

        WriteLocal("a.txt", "a\r\n2");
        _remote.ThrowChangedOnNextUpdate = true;
        var deferred = await SyncAsync();
        var retried = await SyncAsync();

        deferred.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Deferred);
        retried.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.UpdatedRemote);
        _remote.TextOf(uuid).Should().Be("a\n2");
    }

    [Fact]
    public async Task UIDVALIDITYが変わってもUUIDで対応付けたまま何も変えない()
    {
        WriteLocal("a.txt", "a");
        await SyncAsync();

        _remote.SimulateUidValidityChange();
        var report = await SyncAsync();

        report.Actions.Should().BeEmpty();
        _remote.Uuids.Should().ContainSingle();
        _state.GetAll().Single().UidValidity.Should().Be(_remote.UidValidity);
    }

    [Fact]
    public async Task 日本語と空行と記号と絵文字が往復しても変わらない()
    {
        const string text = "タイトル <>&\"'\r\n\r\n  空白  と\tタブ\r\n絵文字 😀👨‍👩‍👧 終わり ";
        WriteLocal("往復.txt", text);
        await SyncAsync();
        var uuid = UuidOf("往復.txt");

        // iPhone 側の内容を、同じテキストの新しい版に置き換えて読み戻す
        _remote.SimulateEdit(uuid, _remote.TextOf(uuid)! + "\n追記");
        await SyncAsync();

        ReadLocal("往復.txt").Should().Be(text + "\r\n追記");
    }
}
