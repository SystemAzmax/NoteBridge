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

    /// <param name="selectedFiles">同期するファイルとして選んだもの。null ならすべて同期する</param>
    private SyncEngine CreateEngine(bool propagateLocalDeletes = false, IEnumerable<string>? selectedFiles = null)
    {
        var local = new LocalFolderStore(_syncFolder, [".txt", ".md"], TextFileFormat.ForNewFile("utf-8", "CRLF"), 10, _time,
            path => File.Delete(path), selectedFiles);
        return new SyncEngine(_remote, local, _state, new SyncOptions(".txt", propagateLocalDeletes), NullLogger.Instance, _time);
    }

    private async Task<SyncReport> SyncAsync(bool dryRun = false, bool propagateLocalDeletes = false, IEnumerable<string>? selectedFiles = null)
    {
        var report = await CreateEngine(propagateLocalDeletes, selectedFiles).SyncOnceAsync(dryRun);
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

    // ---- 同期するファイルを選んだとき (6.1) ----

    [Fact]
    public async Task 選んだファイルだけメモを作り_iPhoneの新しいメモからはファイルを作らず_本文も読みに行かない()
    {
        WriteLocal("a.txt", "a\r\n1\r\n");
        WriteLocal("b.txt", "b\r\n1\r\n");
        var iPhone = _remote.SimulateNewNote("iPhone のメモ\n本文");

        var first = await SyncAsync(selectedFiles: ["a.txt"]);
        var gets = _remote.GetCount;
        var second = await SyncAsync(selectedFiles: ["a.txt"]);

        first.Actions.Should().ContainSingle().Which.Should().Match<SyncAction>(a => a.Kind == SyncActionKind.CreatedRemote && a.RelativePath == "a.txt");
        _remote.Uuids.Should().HaveCount(2).And.Contain(iPhone);
        LocalFiles().Should().Equal("a.txt", "b.txt");
        second.Actions.Should().BeEmpty();
        _remote.GetCount.Should().Be(gets, "対応付けの無いファイルが無ければ、新しいメモの本文は読まない");
    }

    [Fact]
    public async Task 選んだファイルと同じ内容のメモがあれば_新しく作らずに対応付ける()
    {
        WriteLocal("既存.txt", "既存のメモ\r\n内容\r\n");
        var uuid = _remote.SimulateNewNote("既存のメモ\n内容");
        _remote.SimulateNewNote("ほかのメモ");

        var report = await SyncAsync(selectedFiles: ["既存.txt"]);

        report.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Linked);
        UuidOf("既存.txt").Should().Be(uuid);
        _remote.Uuids.Should().HaveCount(2);
        LocalFiles().Should().Equal("既存.txt");
    }

    [Fact]
    public async Task 選ぶのをやめたファイルは対応付けを残して比べず_選び直したら続きから同期する()
    {
        WriteLocal("a.txt", "a\r\n1\r\n");
        WriteLocal("b.txt", "b\r\n1\r\n");
        await SyncAsync();
        var uuidB = UuidOf("b.txt");

        // b.txt を選ばずに、b.txt を編集・iPhone で a のメモを編集
        WriteLocal("b.txt", "b\r\n2\r\n");
        _remote.SimulateEdit(UuidOf("a.txt"), "a\n2");
        var unselected = await SyncAsync(selectedFiles: ["a.txt"]);

        unselected.Actions.Should().ContainSingle().Which.Kind.Should().Be(SyncActionKind.UpdatedLocal);
        _remote.TextOf(uuidB).Should().Be("b\n1", "選んでいないファイルの変更は反映しない");
        _state.GetAll().Single(e => e.NoteUuid == uuidB).IsDeleted.Should().BeFalse("削除とはみなさない");

        // また b.txt も同期する
        var reselected = await SyncAsync();

        reselected.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.UpdatedRemote && a.RelativePath == "b.txt");
        _remote.TextOf(uuidB).Should().Be("b\n2");
        _remote.Uuids.Should().HaveCount(2);
        LocalFiles().Should().Equal("a.txt", "b.txt");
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
    public async Task メモが見当たらなくなったあとにファイルを変えていたら_消さずに新しいメモを作る()
    {
        WriteLocal("a.txt", "a");
        await SyncAsync();
        var oldUuid = UuidOf("a.txt");
        _remote.SimulateDelete(oldUuid);
        await SyncAsync();

        WriteLocal("a.txt", "a\r\n書き足した");
        var second = await SyncAsync();

        second.Actions.Should().Contain(a => a.Kind == SyncActionKind.RemoteMissing);
        second.Actions.Should().Contain(a => a.Kind == SyncActionKind.CreatedRemote);
        second.Actions.Should().NotContain(a => a.Kind == SyncActionKind.DeletedLocal);
        File.Exists(LocalPath("a.txt")).Should().BeTrue();
        var newUuid = _state.GetAll().Single(e => !e.IsDeleted).NoteUuid;
        newUuid.Should().NotBe(oldUuid);
        _remote.TextOf(newUuid).Should().Be("a\n書き足した");
    }

    [Fact]
    public async Task 対応付けのあるメモが1件も見当たらないときは_何回続いてもファイルを消さない()
    {
        WriteLocal("a.txt", "a");
        WriteLocal("b.txt", "b");
        await SyncAsync();
        var uuids = _state.GetAll().Select(e => e.NoteUuid).ToList();
        uuids.ForEach(_remote.Hide);

        for (var i = 0; i < 3; i++)
        {
            var report = await SyncAsync();
            report.Actions.Should().HaveCount(2).And.OnlyContain(a => a.Kind == SyncActionKind.RemoteMissing);
        }

        LocalFiles().Should().Equal("a.txt", "b.txt");
        _state.GetAll().Should().OnlyContain(e => e.MissingCount == 0 && !e.IsDeleted);
        uuids.ForEach(_remote.Unhide);
        (await SyncAsync()).Actions.Should().BeEmpty();
    }

    [Fact]
    public async Task メモの内容で上書きする直前にファイルが保存されたら_上書きせずに次の同期で比べ直す()
    {
        WriteLocal("a.txt", "a");
        await SyncAsync();
        _remote.SimulateEdit(UuidOf("a.txt"), "a\nメモで変えた");
        _remote.BeforeGet = () => WriteLocal("a.txt", "a\r\nファイルで変えた");

        var report = await SyncAsync();
        _remote.BeforeGet = null;

        report.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Deferred);
        ReadLocal("a.txt").Should().Be("a\r\nファイルで変えた");
        // 次の同期では、両方が変わったので競合として扱い、どちらの内容も残す
        (await SyncAsync()).Actions.Should().Contain(a => a.Kind == SyncActionKind.Conflict);
        ReadLocal("a.txt").Should().Be("a\r\nファイルで変えた");
    }

    [Fact]
    public async Task 上書きを見送ったときも_メモが見つかったことは状態に残す()
    {
        WriteLocal("a.txt", "a");
        await SyncAsync();
        var uuid = UuidOf("a.txt");
        _remote.Hide(uuid);
        await SyncAsync();
        _state.GetAll().Single().MissingCount.Should().Be(1);

        _remote.Unhide(uuid);
        _remote.SimulateEdit(uuid, "a\nメモで変えた");
        _remote.BeforeGet = () => WriteLocal("a.txt", "a\r\nファイルで変えた");
        var report = await SyncAsync();
        _remote.BeforeGet = null;

        report.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Deferred);
        _state.GetAll().Single().MissingCount.Should().Be(0);
    }

    [Fact]
    public async Task 上書きを見送ったときは読み取り専用にならず_次の同期で読み取り専用になったことを知らせる()
    {
        WriteLocal("a.txt", "a");
        await SyncAsync();
        var uuid = UuidOf("a.txt");
        _remote.SimulateEdit(uuid, "a\n画像を足した", readOnly: true);
        _remote.BeforeGet = () => WriteLocal("a.txt", "a\r\nファイルで変えた");

        var deferred = await SyncAsync();
        _remote.BeforeGet = null;

        deferred.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Deferred);
        _state.GetAll().Single().IsReadOnly.Should().BeFalse();
        // ファイルを元に戻すと、次の同期でメモの内容で上書きし、読み取り専用になったことを知らせる
        WriteLocal("a.txt", "a");
        var next = await SyncAsync();
        next.Actions.Should().Contain(a => a.Kind == SyncActionKind.UpdatedLocal);
        next.Actions.Should().Contain(a => a.Kind == SyncActionKind.ReadOnlyDetected);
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

    // ---- 同じメモの版が複数並んだとき ----

    [Fact]
    public async Task 同じメモの版が並んでいる間は少し待ち_iPhoneが古い版を片付けたら普通に反映する()
    {
        WriteLocal("a.txt", "a\r\n1");
        await SyncAsync();
        var uuid = UuidOf("a.txt");

        _remote.SimulateEditInProgress(uuid, "a\n2");
        var waiting = await SyncAsync();

        waiting.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Deferred);
        ReadLocal("a.txt").Should().Be("a\r\n1");
        _state.GetAll().Single().MultipleVersionsSince.Should().NotBeNull();

        _remote.SimulateFinishEdit(uuid);
        var applied = await SyncAsync();

        applied.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.UpdatedLocal);
        ReadLocal("a.txt").Should().Be("a\r\n2");
        LocalFiles().Should().Equal("a.txt");
        _state.GetAll().Single().MultipleVersionsSince.Should().BeNull();
    }

    [Fact]
    public async Task 同じメモの版が並んだままなら競合として_ファイルと違う版を競合ファイルに残す()
    {
        // 実機で起きたこと: NoteBridge が書いた版と、iPhone がその前の版をもとに書いた版が、両方フォルダーに残った
        WriteLocal("a.txt", "a\r\nWindows");
        await SyncAsync();
        var uuid = UuidOf("a.txt");
        _remote.SimulateEditInProgress(uuid, "a\niPhone");

        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Deferred);
        var conflict = await SyncAsync();

        conflict.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Conflict);
        ReadLocal("a.txt").Should().Be("a\r\nWindows");
        ReadLocal("a (iPhone 競合 2026-12-08 1422).txt").Should().Be("a\r\niPhone");
        _remote.UpdateCount.Should().Be(0);
        _remote.Trash.Should().BeEmpty();

        // ファイルがそのままなら何もしない
        (await SyncAsync()).Actions.Should().BeEmpty();

        // ファイルを直して保存したら、その内容で 1 つの版にまとめ、並んでいた版はゴミ箱へ移す
        WriteLocal("a.txt", "a\r\nWindows\r\niPhone");
        var resolved = await SyncAsync();

        resolved.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.ConflictResolved);
        _remote.TextOf(uuid).Should().Be("a\nWindows\niPhone");
        _remote.VersionCount(uuid).Should().Be(1);
        _remote.Trash.Select(t => t.Text).Should().BeEquivalentTo("a\nWindows", "a\niPhone");
        (await SyncAsync()).Actions.Should().BeEmpty();
    }

    [Fact]
    public async Task 版が並んだときにファイルも編集されていたら_前回の内容の版は競合ファイルにしない()
    {
        WriteLocal("a.txt", "a\r\n1");
        await SyncAsync();
        var uuid = UuidOf("a.txt");

        _remote.SimulateEditInProgress(uuid, "a\niPhone");
        WriteLocal("a.txt", "a\r\nWindows");
        await SyncAsync();
        var conflict = await SyncAsync();

        conflict.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Conflict);
        LocalFiles().Should().Equal("a (iPhone 競合 2026-12-08 1422).txt", "a.txt");
        ReadLocal("a (iPhone 競合 2026-12-08 1422).txt").Should().Be("a\r\niPhone");
        ReadLocal("a.txt").Should().Be("a\r\nWindows");
        _remote.UpdateCount.Should().Be(0);
    }

    [Fact]
    public async Task 並んだ版がどれもファイルと同じ内容なら_ファイルの内容で1つにまとめる()
    {
        WriteLocal("a.txt", "a\r\n1");
        await SyncAsync();
        var uuid = UuidOf("a.txt");

        _remote.SimulateEditInProgress(uuid, "a\n1");
        await SyncAsync();
        var merged = await SyncAsync();

        merged.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Merged);
        _remote.VersionCount(uuid).Should().Be(1);
        LocalFiles().Should().Equal("a.txt");
        (await SyncAsync()).Actions.Should().BeEmpty();
    }

    [Fact]
    public async Task 競合中にファイルの保存とiPhoneの編集が重なったら_メモを上書きせずに競合を続ける()
    {
        WriteLocal("メモ.txt", "メモ\r\n元");
        await SyncAsync();
        var uuid = UuidOf("メモ.txt");
        WriteLocal("メモ.txt", "メモ\r\nWindows");
        _remote.SimulateEdit(uuid, "メモ\niPhone");
        await SyncAsync();

        WriteLocal("メモ.txt", "メモ\r\nまとめた");
        _remote.SimulateEdit(uuid, "メモ\niPhone 2");
        var again = await SyncAsync();

        again.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Conflict);
        ReadLocal("メモ (iPhone 競合 2026-12-08 1422).txt").Should().Be("メモ\r\niPhone 2");
        _remote.TextOf(uuid).Should().Be("メモ\niPhone 2");

        // 次に保存し直したら、その内容でメモを更新する
        WriteLocal("メモ.txt", "メモ\r\nまとめた 2");
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.ConflictResolved);
        _remote.TextOf(uuid).Should().Be("メモ\nまとめた 2");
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
        var created = await SyncAsync();
        File.GetAttributes(LocalPath("写真.txt")).Should().HaveFlag(FileAttributes.ReadOnly);
        created.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.ReadOnlyDetected && a.RelativePath == "写真.txt");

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
        var updated = await SyncAsync();

        ReadLocal("写真.txt").Should().Be("写真\r\n説明を直した\r\n");
        updated.Actions.Should().NotContain(a => a.Kind == SyncActionKind.ReadOnlyDetected);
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
