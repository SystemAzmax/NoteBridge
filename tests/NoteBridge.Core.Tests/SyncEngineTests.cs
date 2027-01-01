using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NoteBridge.Core.Conversion;
using NoteBridge.Core.Local;
using NoteBridge.Core.Notes;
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
    /// <param name="extensions">同期する拡張子。null なら .txt と .md</param>
    private SyncEngine CreateEngine(bool propagateLocalDeletes = false, IEnumerable<string>? selectedFiles = null,
        IEnumerable<string>? extensions = null, string newFileEncoding = "utf-8", ILogger? logger = null)
    {
        var local = new LocalFolderStore(_syncFolder, extensions ?? [".txt", ".md"], TextFileFormat.ForNewFile(newFileEncoding, "CRLF"), 10, _time,
            path => File.Delete(path), selectedFiles);
        return new SyncEngine(_remote, local, _state, new SyncOptions(".txt", propagateLocalDeletes), logger ?? NullLogger.Instance, _time);
    }

    private async Task<SyncReport> SyncAsync(bool dryRun = false, bool propagateLocalDeletes = false, IEnumerable<string>? selectedFiles = null,
        IEnumerable<string>? extensions = null, string newFileEncoding = "utf-8")
    {
        var report = await CreateEngine(propagateLocalDeletes, selectedFiles, extensions, newFileEncoding).SyncOnceAsync(dryRun);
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
    public async Task 一行目にファイル名を入れる直前にファイルが保存されたら_上書きせずに次の同期でメモを作る()
    {
        WriteLocal("無題のメモ.txt", "\r\n本文\r\n");
        // 新しいメモの本文を読みに行っている間に、利用者がファイルを保存する
        _remote.SimulateNewNote("別のメモ");
        _remote.BeforeGet = () => WriteLocal("無題のメモ.txt", "\r\n本文\r\n書き足した\r\n");

        var report = await SyncAsync();
        _remote.BeforeGet = null;

        report.Of(SyncActionKind.Deferred).Should().ContainSingle(a => a.RelativePath == "無題のメモ.txt");
        ReadLocal("無題のメモ.txt").Should().Be("\r\n本文\r\n書き足した\r\n");

        await SyncAsync();
        ReadLocal("無題のメモ.txt").Should().Be("無題のメモ\r\n\r\n本文\r\n書き足した\r\n");
        _remote.TextOf(UuidOf("無題のメモ.txt")).Should().Be("無題のメモ\n\n本文\n書き足した");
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

    // ---- 文字コード (6.8) ----

    [Fact]
    public async Task ShiftJISのファイルに書けない文字がメモに入ったら_UTF8に変えて書いて知らせ_メモは化けない()
    {
        File.WriteAllBytes(LocalPath("sjis.txt"), TextFileFormat.ShiftJis.GetBytes("買い物\r\n牛乳\r\n"));
        await SyncAsync();
        var uuid = UuidOf("sjis.txt");
        const string edited = "買い物\n牛乳😄\n10時〜12時 ♡ café";
        _remote.SimulateEdit(uuid, edited);

        var planned = await SyncAsync(dryRun: true);
        var report = await SyncAsync();

        planned.Of(SyncActionKind.EncodingChanged).Should().ContainSingle();
        report.Actions.Select(a => a.Kind).Should().Equal(SyncActionKind.UpdatedLocal, SyncActionKind.EncodingChanged);
        report.Actions[1].RelativePath.Should().Be("sjis.txt");
        File.ReadAllBytes(LocalPath("sjis.txt")).Should().Equal([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(edited.Replace("\n", "\r\n") + "\r\n")]);
        (await SyncAsync()).Actions.Should().BeEmpty();
        _remote.TextOf(uuid).Should().Be(edited);
        _remote.UpdateCount.Should().Be(0);

        // 一度 UTF-8 にしたら、次からは知らせない
        _remote.SimulateEdit(uuid, edited + "\n🍞");
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.UpdatedLocal);
    }

    [Fact]
    public async Task 新しいファイルがShiftJISの設定でも_書けない文字のあるメモはUTF8のファイルにする()
    {
        var plain = _remote.SimulateNewNote("書ける\n日本語");
        var emoji = _remote.SimulateNewNote("書けない\n😄");

        var report = await SyncAsync(newFileEncoding: "shift_jis");

        report.Of(SyncActionKind.EncodingChanged).Should().ContainSingle(a => a.RelativePath == "書けない.txt");
        File.ReadAllBytes(LocalPath("書ける.txt")).Should().Equal(TextFileFormat.ShiftJis.GetBytes("書ける\r\n日本語\r\n"));
        ReadLocal("書けない.txt").Should().Be("書けない\r\n😄\r\n");
        (await SyncAsync(newFileEncoding: "shift_jis")).Actions.Should().BeEmpty();
        _remote.TextOf(plain).Should().Be("書ける\n日本語");
        _remote.TextOf(emoji).Should().Be("書けない\n😄");
    }

    [Fact]
    public async Task ShiftJISのファイルが競合したときも_競合ファイルのiPhoneの内容は化けない()
    {
        File.WriteAllBytes(LocalPath("sjis.txt"), TextFileFormat.ShiftJis.GetBytes("題\r\n元\r\n"));
        await SyncAsync();
        File.WriteAllBytes(LocalPath("sjis.txt"), TextFileFormat.ShiftJis.GetBytes("題\r\nWindows\r\n"));
        _remote.SimulateEdit(UuidOf("sjis.txt"), "題\niPhone 😄");

        var report = await SyncAsync();

        var conflict = report.Of(SyncActionKind.Conflict).Single().Detail!;
        report.Of(SyncActionKind.EncodingChanged).Should().ContainSingle(a => a.RelativePath == conflict);
        ReadLocal(conflict).Should().Be("題\r\niPhone 😄\r\n");
        File.ReadAllBytes(LocalPath("sjis.txt")).Should().Equal(TextFileFormat.ShiftJis.GetBytes("題\r\nWindows\r\n"), "元のファイルの文字コードは変えない");
    }

    [Fact]
    public async Task 一行目に入れるファイル名をShiftJISで書けなければ_UTF8に変えて書く()
    {
        File.WriteAllBytes(LocalPath("café.txt"), TextFileFormat.ShiftJis.GetBytes("\r\n日本語\r\n"));

        (await SyncAsync(dryRun: true)).Of(SyncActionKind.EncodingChanged).Should().ContainSingle();
        var report = await SyncAsync();

        report.Of(SyncActionKind.EncodingChanged).Should().ContainSingle(a => a.RelativePath == "café.txt");
        _remote.TextOf(UuidOf("café.txt")).Should().Be("café\n\n日本語");
        ReadLocal("café.txt").Should().Be("café\r\n\r\n日本語\r\n");
        (await SyncAsync()).Actions.Should().BeEmpty();
    }

    [Fact]
    public async Task 一行目にファイル名を入れて文字コードを変えたあと_メモを作れなくても_変えたことを1回だけ知らせる()
    {
        File.WriteAllBytes(LocalPath("café.txt"), TextFileFormat.ShiftJis.GetBytes("\r\n日本語\r\n"));
        _remote.BeforeCreate = () => throw new NoteStoreConnectionException("切断", new IOException(), isAuthenticationFailure: false);
        var report = new SyncReport(dryRun: false);

        await CreateEngine().Invoking(e => e.SyncOnceAsync(report)).Should().ThrowAsync<NoteStoreConnectionException>();
        _remote.BeforeCreate = null;

        report.Actions.Should().ContainSingle().Which.Should().Match<SyncAction>(a => a.Kind == SyncActionKind.EncodingChanged && a.RelativePath == "café.txt");
        (await SyncAsync()).Actions.Should().ContainSingle().Which.Kind.Should().Be(SyncActionKind.CreatedRemote);
        _remote.TextOf(UuidOf("café.txt")).Should().Be("café\n\n日本語");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 対応していない文字コードのファイルは_同期せずに一度だけ知らせ_保存し直されたら続きから同期する(bool propagateLocalDeletes)
    {
        var ansi = Encoding.GetEncoding(1252);
        WriteLocal("a.txt", "cafe\r\n1");
        WriteLocal("b.txt", "b");
        await SyncAsync();
        var uuid = UuidOf("a.txt");
        File.WriteAllBytes(LocalPath("a.txt"), ansi.GetBytes("café au lait\r\n2"));
        File.WriteAllBytes(LocalPath("新規.txt"), ansi.GetBytes("résumé\r\n"));
        WriteLocal("b.txt", "b\r\n2");
        _remote.SimulateEdit(uuid, "cafe\niPhone");
        var engine = CreateEngine(propagateLocalDeletes);

        // ドライラン (初回の同期の確認) で見せただけでは、知らせたことにしない
        (await engine.SyncOnceAsync(dryRun: true)).Of(SyncActionKind.UnsupportedEncoding).Should().HaveCount(2);
        var first = await engine.SyncOnceAsync(dryRun: false);
        var second = await engine.SyncOnceAsync(dryRun: false);
        var third = await engine.SyncOnceAsync(dryRun: false);

        first.Of(SyncActionKind.UnsupportedEncoding).Select(a => a.RelativePath).Should().BeEquivalentTo("a.txt", "新規.txt");
        first.Of(SyncActionKind.UpdatedRemote).Should().ContainSingle(a => a.RelativePath == "b.txt", "ほかのファイルは同期を続ける");
        second.Actions.Should().BeEmpty();
        third.Actions.Should().BeEmpty();
        File.ReadAllBytes(LocalPath("a.txt")).Should().Equal(ansi.GetBytes("café au lait\r\n2"));
        _remote.TextOf(uuid).Should().Be("cafe\niPhone");
        _remote.CreateCount.Should().Be(2);

        WriteLocal("新規.txt", "résumé\r\n");
        WriteLocal("a.txt", "cafe\r\n1");
        var saved = await engine.SyncOnceAsync(dryRun: false);

        saved.Of(SyncActionKind.CreatedRemote).Should().ContainSingle(a => a.Title == "résumé");
        ReadLocal("a.txt").Should().Be("cafe\r\niPhone");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 対応していない文字コードのファイルを改名しても_削除とみなさず_保存し直されたら続きから同期する(bool changedBeforeRename)
    {
        var ansi = Encoding.GetEncoding(1252);
        WriteLocal("b.txt", "b");
        File.WriteAllBytes(LocalPath("a.txt"), TextFileFormat.ShiftJis.GetBytes("題"));
        await SyncAsync();
        var uuid = UuidOf("a.txt");
        File.WriteAllBytes(LocalPath("a.txt"), ansi.GetBytes("café"));
        var engine = CreateEngine(propagateLocalDeletes: true);
        if (changedBeforeRename)
        {
            // 動いている間に見つけた内容を覚えていて、そのあとの改名と比べる
            await engine.SyncOnceAsync(dryRun: false);
        }
        else
        {
            // 1.1.0 までは、Shift_JIS として読んだ内容で対応付けていた
            var entry = _state.GetAll().Single(e => e.NoteUuid == uuid);
            entry.LocalHash = new LocalFolderStore(_syncFolder, [".txt"], TextFileFormat.ForNewFile("utf-8", "CRLF"), 10).HashOfUnsupported("a.txt");
            _state.Save(entry);
        }
        File.Move(LocalPath("a.txt"), LocalPath("改名.txt"));

        var renamed = await engine.SyncOnceAsync(dryRun: false);

        renamed.Of(SyncActionKind.Renamed).Should().ContainSingle(a => a.RelativePath == "改名.txt" && a.NoteUuid == uuid);
        _remote.Trash.Should().BeEmpty();
        UuidOf("改名.txt").Should().Be(uuid);
        (await engine.SyncOnceAsync(dryRun: false)).Actions.Should().BeEmpty();

        WriteLocal("改名.txt", "café");
        (await engine.SyncOnceAsync(dryRun: false)).Of(SyncActionKind.UpdatedRemote).Should().ContainSingle(a => a.RelativePath == "改名.txt");
        _remote.TextOf(uuid).Should().Be("café");
        _remote.CreateCount.Should().Be(2);
    }

    [Fact]
    public async Task 対応していない文字コードのファイルを消したら_ほかの対応していないファイルを改名先とみなさない()
    {
        var ansi = Encoding.GetEncoding(1252);
        WriteLocal("a.txt", "a");
        WriteLocal("b.txt", "b");
        await SyncAsync();
        var uuid = UuidOf("a.txt");
        File.WriteAllBytes(LocalPath("a.txt"), ansi.GetBytes("café"));
        File.WriteAllBytes(LocalPath("別.txt"), ansi.GetBytes("résumé"));
        var engine = CreateEngine(propagateLocalDeletes: true);
        await engine.SyncOnceAsync(dryRun: false);
        File.Delete(LocalPath("a.txt"));

        var report = await engine.SyncOnceAsync(dryRun: false);

        report.Of(SyncActionKind.Renamed).Should().BeEmpty();
        _remote.Trash.Should().ContainSingle(t => t.Uuid == uuid);
    }

    [Fact]
    public async Task 対応していない文字コードのファイルは_続けて見つけている間も_同期していないファイルとして数える()
    {
        WriteLocal("b.txt", "b");
        File.WriteAllBytes(LocalPath("a.txt"), Encoding.GetEncoding(1252).GetBytes("café"));
        var engine = CreateEngine();

        var first = await engine.SyncOnceAsync(dryRun: false);
        var second = await engine.SyncOnceAsync(dryRun: false);
        WriteLocal("a.txt", "café");
        var saved = await engine.SyncOnceAsync(dryRun: false);

        first.UnsupportedFiles.Should().Equal("a.txt");
        second.Actions.Should().BeEmpty();
        second.UnsupportedFiles.Should().Equal("a.txt");
        saved.UnsupportedFiles.Should().BeEmpty();
    }

    [Fact]
    public async Task メモで編集していない行は_正規化で変わる文字もファイルの元のまま残す()
    {
        // 旧字体の「神」(U+FA19) は、正規化すると「神」(U+795E) になる
        File.WriteAllBytes(LocalPath("sjis.txt"), TextFileFormat.ShiftJis.GetBytes("題\r\n\uFA19社\r\n1\r\n"));
        WriteLocal("utf8.txt", "題2\r\n10 \u212B\r\n1\r\n");
        await SyncAsync();
        _remote.SimulateEdit(UuidOf("sjis.txt"), "題\n\u795E社\n2");
        _remote.SimulateEdit(UuidOf("utf8.txt"), "題2\n10 \u00C5\n2");

        await SyncAsync();

        File.ReadAllBytes(LocalPath("sjis.txt")).Should().Equal(TextFileFormat.ShiftJis.GetBytes("題\r\n\uFA19社\r\n2\r\n"));
        File.ReadAllBytes(LocalPath("utf8.txt")).Should().Equal(Encoding.UTF8.GetBytes("題2\r\n10 \u212B\r\n2\r\n"));
        (await SyncAsync()).Actions.Should().BeEmpty();
        _remote.UpdateCount.Should().Be(0);

        // 競合ファイルも同じ
        File.WriteAllBytes(LocalPath("sjis.txt"), TextFileFormat.ShiftJis.GetBytes("題\r\n\uFA19社\r\nWindows\r\n"));
        _remote.SimulateEdit(UuidOf("sjis.txt"), "題\n\u795E社\niPhone");
        var conflict = (await SyncAsync()).Of(SyncActionKind.Conflict).Single().Detail!;
        File.ReadAllBytes(LocalPath(conflict)).Should().Equal(TextFileFormat.ShiftJis.GetBytes("題\r\n\uFA19社\r\niPhone\r\n"));
    }

    [Fact]
    public async Task 空のファイルとBOMだけのファイルと改行が混ざったファイルも_同期が落ち着く()
    {
        File.WriteAllBytes(LocalPath("空.txt"), []);
        File.WriteAllBytes(LocalPath("BOMだけ.txt"), [0xEF, 0xBB, 0xBF]);
        File.WriteAllBytes(LocalPath("混在.txt"), "a\r\nb\nc\rd\r\n"u8.ToArray());

        await SyncAsync();

        _remote.TextOf(UuidOf("空.txt")).Should().Be("空");
        _remote.TextOf(UuidOf("BOMだけ.txt")).Should().Be("BOMだけ");
        _remote.TextOf(UuidOf("混在.txt")).Should().Be("a\nb\nc\nd");
        ReadLocal("空.txt").Trim().Should().Be("空");
        File.ReadAllBytes(LocalPath("BOMだけ.txt")).Should().StartWith([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("BOMだけ")]);
        File.ReadAllBytes(LocalPath("混在.txt")).Should().Equal("a\r\nb\nc\rd\r\n"u8.ToArray(), "同期しただけでは書き換えない");
        (await SyncAsync()).Actions.Should().BeEmpty();
    }

    // ---- 読めないファイル (6.8) ----

    [Fact]
    public async Task 扱えない文字のあるファイルは_そのファイルだけのエラーにして_ほかのファイルを同期する()
    {
        WriteLocal("a.txt", "a");
        WriteLocal("b.txt", "b");
        await SyncAsync();
        var uuid = UuidOf("a.txt");
        WriteLocal("a.txt", "a\uFFFE");
        WriteLocal("b.txt", "b\r\n2");

        var report = await CreateEngine(propagateLocalDeletes: true).SyncOnceAsync(dryRun: false);

        report.Of(SyncActionKind.Error).Should().ContainSingle(a => a.RelativePath == "a.txt" && a.Detail!.Contains("U+FFFE"));
        report.Of(SyncActionKind.UpdatedRemote).Should().ContainSingle(a => a.RelativePath == "b.txt");
        _remote.TextOf(uuid).Should().Be("a", "削除とはみなさない");

        WriteLocal("a.txt", "a\r\n直した");
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.UpdatedRemote && a.RelativePath == "a.txt");
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task 読む権限の無いファイルは_そのファイルだけのエラーにして_ほかのファイルを同期する()
    {
        WriteLocal("a.txt", "a");
        WriteLocal("b.txt", "b");
        await SyncAsync();
        var uuid = UuidOf("a.txt");
        WriteLocal("b.txt", "b\r\n2");
        var file = new FileInfo(LocalPath("a.txt"));
        var deny = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ReadData, AccessControlType.Deny);
        var security = file.GetAccessControl();
        security.AddAccessRule(deny);
        file.SetAccessControl(security);
        try
        {
            var report = await CreateEngine(propagateLocalDeletes: true).SyncOnceAsync(dryRun: false);

            report.Of(SyncActionKind.Error).Should().ContainSingle(a => a.RelativePath == "a.txt");
            report.Of(SyncActionKind.UpdatedRemote).Should().ContainSingle(a => a.RelativePath == "b.txt");
            _remote.TextOf(uuid).Should().Be("a", "削除とはみなさない");
        }
        finally
        {
            security.RemoveAccessRule(deny);
            file.SetAccessControl(security);
        }
        (await SyncAsync()).Actions.Should().BeEmpty();
    }

    [Fact]
    public async Task 対応していない文字コードの間にメモが削除されても_対応付けを残し_保存し直されてから数える()
    {
        WriteLocal("a.txt", "a");
        WriteLocal("b.txt", "b");
        await SyncAsync();
        File.WriteAllBytes(LocalPath("a.txt"), Encoding.GetEncoding(1252).GetBytes("résumé"));
        _remote.SimulateDelete(UuidOf("a.txt"));

        for (var i = 0; i < 3; i++)
        {
            (await SyncAsync()).Actions.Should().OnlyContain(a => a.Kind == SyncActionKind.UnsupportedEncoding);
        }

        LocalFiles().Should().Equal("a.txt", "b.txt");
        WriteLocal("a.txt", "a");
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.RemoteMissing && a.RelativePath == "a.txt");
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.DeletedLocal && a.RelativePath == "a.txt");
        LocalFiles().Should().Equal("b.txt");
    }

    // ---- 同期の対象から外れる名前と拡張子 (6.1) ----

    [Theory]
    [InlineData("~下書き", "_~下書き.txt")]
    [InlineData(".~lock.メモ", "_.~lock.メモ.txt")]
    [InlineData("会議 (iPhone 競合 2026-12-08 1816)", "会議 (iPhone 競合 2026-12-08 1816)_.txt")]
    public async Task 対象から外れる名前になるタイトルのメモも_作ったファイルを続けて同期する(string title, string fileName)
    {
        var uuid = _remote.SimulateNewNote(title + "\n本文");

        await SyncAsync(propagateLocalDeletes: true);

        LocalFiles().Should().Equal(fileName);
        (await SyncAsync(propagateLocalDeletes: true)).Actions.Should().BeEmpty();
        WriteLocal(fileName, title + "\r\n本文 2");
        await SyncAsync(propagateLocalDeletes: true);
        _remote.TextOf(uuid).Should().Be(title + "\n本文 2");
    }

    [Fact]
    public async Task 前の版が作った対象外の名前のファイルは_削除されたとみなさない()
    {
        // 1.1.0 までは「~下書き.txt」のような名前で作り、対応付けていた
        WriteLocal("下書き.txt", "~下書き");
        await SyncAsync();
        var entry = _state.GetAll().Single();
        File.Move(LocalPath("下書き.txt"), LocalPath("~下書き.txt"));
        entry.RelativePath = "~下書き.txt";
        _state.Save(entry);

        var report = await SyncAsync(propagateLocalDeletes: true);

        report.Actions.Should().BeEmpty();
        _remote.TextOf(entry.NoteUuid).Should().Be("~下書き");
        _state.GetAll().Single().IsDeleted.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 同期する拡張子を外しても_削除されたとみなさず_戻したら続きから同期する(bool propagateLocalDeletes)
    {
        WriteLocal("a.md", "a");
        WriteLocal("b.txt", "b");
        await SyncAsync();
        var uuid = UuidOf("a.md");

        var removed = await SyncAsync(propagateLocalDeletes: propagateLocalDeletes, extensions: [".txt"]);
        _remote.SimulateEdit(uuid, "a\niPhone");
        await SyncAsync(propagateLocalDeletes: propagateLocalDeletes, extensions: [".txt"]);

        removed.Actions.Should().BeEmpty();
        ReadLocal("a.md").Should().Be("a");
        LocalFiles().Should().Equal("a.md", "b.txt");
        _remote.Uuids.Should().HaveCount(2);

        var restored = await SyncAsync(propagateLocalDeletes: propagateLocalDeletes);

        restored.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.UpdatedLocal && a.RelativePath == "a.md");
        ReadLocal("a.md").Should().Be("a\r\niPhone");
        _remote.CreateCount.Should().Be(2);
    }

    [Fact]
    public async Task 拡張子を外している間にメモが削除されても_対応付けを残し_戻してから数える()
    {
        WriteLocal("a.md", "a");
        WriteLocal("b.txt", "b");
        await SyncAsync();
        _remote.SimulateDelete(UuidOf("a.md"));

        for (var i = 0; i < 3; i++)
        {
            (await SyncAsync(extensions: [".txt"])).Actions.Should().BeEmpty();
        }

        LocalFiles().Should().Equal("a.md", "b.txt");
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.RemoteMissing && a.RelativePath == "a.md");
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.DeletedLocal && a.RelativePath == "a.md");
        LocalFiles().Should().Equal("b.txt");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 隠しファイルにしても_削除されたとみなさない(bool propagateLocalDeletes)
    {
        WriteLocal("a.txt", "a");
        await SyncAsync();
        File.SetAttributes(LocalPath("a.txt"), FileAttributes.Hidden);

        (await SyncAsync(propagateLocalDeletes: propagateLocalDeletes)).Actions.Should().BeEmpty();

        _remote.TextOf(UuidOf("a.txt")).Should().Be("a");
        _state.GetAll().Single().IsDeleted.Should().BeFalse();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ファイルを読んでいる途中でフォルダーが見えなくなっても_削除とみなさず_戻ったら続きから同期する(bool propagateLocalDeletes, bool isJunction)
    {
        // ジャンクションでは、行き先が見えなくなってもジャンクションは残る
        var folder = _syncFolder;
        if (isJunction)
        {
            folder = Path.Combine(_root.Path, "行き先");
            Directory.Move(_syncFolder, folder);
            TempFolder.CreateJunction(_syncFolder, folder);
        }
        foreach (var name in new[] { "b", "c", "d" })
        {
            WriteLocal(name + ".txt", name);
        }
        await SyncAsync();
        var away = folder + " (外した)";
        // 一覧の最初のファイルを読んだところで、フォルダーが見えなくなる
        File.WriteAllBytes(LocalPath("a.txt"), Encoding.GetEncoding(1252).GetBytes("café au lait\r\n"));
        var engine = CreateEngine(propagateLocalDeletes, logger: new ActionLogger(message =>
        {
            if (message.Contains("a.txt") && Directory.Exists(folder))
            {
                Directory.Move(folder, away);
            }
        }));

        var sync = () => engine.SyncOnceAsync(dryRun: false);

        (await sync.Should().ThrowAsync<DirectoryNotFoundException>()).WithMessage($"*{_syncFolder}*");
        Directory.Exists(folder).Should().BeFalse("見えない間に、空のフォルダーを作らない");
        _state.GetAll().Should().HaveCount(3).And.OnlyContain(e => !e.IsDeleted);

        Directory.Move(away, folder);
        File.Delete(LocalPath("a.txt"));
        (await SyncAsync(propagateLocalDeletes: propagateLocalDeletes)).Actions.Should().BeEmpty();
        _remote.CreateCount.Should().Be(3, "メモを重ねて作らない");
        _remote.Trash.Should().BeEmpty();
    }

    [Fact]
    public async Task ファイルを読んでいる途中でフォルダーが見えなくなったら_同じ内容のファイルがあっても_改名とみなさない()
    {
        WriteLocal("b.txt", "同じ内容");
        await SyncAsync();
        // 対応付けの無い 0.txt と a.txt を読んだところで、フォルダーが見えなくなる (b.txt は「無い」ことになる)
        WriteLocal("0.txt", "同じ内容");
        File.WriteAllBytes(LocalPath("a.txt"), Encoding.GetEncoding(1252).GetBytes("café au lait\r\n"));
        var away = _syncFolder + " (外した)";
        var engine = CreateEngine(logger: new ActionLogger(message =>
        {
            if (message.Contains("a.txt") && Directory.Exists(_syncFolder))
            {
                Directory.Move(_syncFolder, away);
            }
        }));

        var sync = () => engine.SyncOnceAsync(dryRun: false);

        await sync.Should().ThrowAsync<DirectoryNotFoundException>();
        _state.GetAll().Should().ContainSingle().Which.RelativePath.Should().Be("b.txt");

        Directory.Move(away, _syncFolder);
        File.Delete(LocalPath("a.txt"));
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.CreatedRemote && a.RelativePath == "0.txt");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ファイルを読み終わったあとでフォルダーが見えなくなっても_削除を記録せずに打ち切る(bool propagateLocalDeletes)
    {
        WriteLocal("a.txt", "a");
        WriteLocal("b.txt", "b");
        await SyncAsync();
        var (a, b) = (UuidOf("a.txt"), UuidOf("b.txt"));
        // a.txt は両方で同じ内容に変わっていて、ファイルには書かない。b.txt は消してある
        WriteLocal("a.txt", "a\r\n2");
        _remote.SimulateEdit(a, "a\n2");
        File.Delete(LocalPath("b.txt"));
        var away = _syncFolder + " (外した)";
        _remote.BeforeGet = () => Directory.Move(_syncFolder, away);
        var engine = CreateEngine(propagateLocalDeletes);

        var sync = () => engine.SyncOnceAsync(dryRun: false);

        await sync.Should().ThrowAsync<DirectoryNotFoundException>();
        _state.GetAll().Should().HaveCount(2).And.OnlyContain(e => !e.IsDeleted);
        _remote.TextOf(b).Should().Be("b");

        // 戻ったら、ほんとうに消えているファイルだけを削除とみなす
        _remote.BeforeGet = null;
        Directory.Move(away, _syncFolder);
        (await SyncAsync(propagateLocalDeletes: propagateLocalDeletes)).Actions.Should().ContainSingle(x => x.RelativePath == "b.txt")
            .Which.Kind.Should().Be(propagateLocalDeletes ? SyncActionKind.DeletedRemote : SyncActionKind.LocalDeleteNotPropagated);
    }

    [Fact]
    public async Task メモの変更を書く直前にフォルダーが見えなくなったら_組の同期を打ち切り_戻ったら書く()
    {
        WriteLocal("a.txt", "a");
        WriteLocal("b.txt", "b");
        await SyncAsync();
        _remote.SimulateEdit(UuidOf("a.txt"), "a\niPhone");
        var away = _syncFolder + " (外した)";
        _remote.BeforeGet = () => Directory.Move(_syncFolder, away);

        var sync = () => CreateEngine().SyncOnceAsync(dryRun: false);

        await sync.Should().ThrowAsync<DirectoryNotFoundException>("ファイルごとの保留にすると、見つからないことが伝わらない");
        Directory.Exists(_syncFolder).Should().BeFalse();

        _remote.BeforeGet = null;
        Directory.Move(away, _syncFolder);
        await SyncAsync();
        ReadLocal("a.txt").Should().Be("a\r\niPhone");
        LocalFiles().Should().Equal("a.txt", "b.txt");
    }

    // ---- 使用中のファイル ----

    /// <summary>ほかのアプリが開いていて、読めないようにする</summary>
    private FileStream Lock(string name) => new(LocalPath(name), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    [Fact]
    public async Task 読めるが置き換えられないファイルは_何回同期しても前の履歴を残し_閉じたらiPhoneの編集を反映する()
    {
        WriteLocal("a.txt", "版1");
        await SyncAsync();
        var uuid = UuidOf("a.txt");
        _remote.SimulateEdit(uuid, "版2");
        await SyncAsync();
        _remote.SimulateEdit(uuid, "版3");

        // 世代数 (10) より多く同期する
        using (new FileStream(LocalPath("a.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            for (var i = 0; i < 12; i++)
            {
                (await SyncAsync()).Actions.Should().ContainSingle().Which.Kind.Should().Be(SyncActionKind.Deferred);
            }
        }
        (await SyncAsync()).Of(SyncActionKind.UpdatedLocal).Should().ContainSingle();

        ReadLocal("a.txt").Should().Be("版3");
        Directory.GetFiles(Path.Combine(_syncFolder, ".notebridge", "history")).Order(StringComparer.Ordinal).Select(File.ReadAllText)
            .Should().Equal("版1", "版2");
    }

    [Fact]
    public async Task 初回の同期で使用中のファイルがあれば_同じ内容かもしれないメモからファイルを作らず_読めたら対応付ける()
    {
        foreach (var name in new[] { "a", "b", "c" })
        {
            WriteLocal(name + ".txt", name);
            _remote.SimulateNewNote(name);
        }
        var engine = CreateEngine();

        using (Lock("b.txt"))
        {
            var plan = await engine.SyncOnceAsync(dryRun: true);
            plan.Of(SyncActionKind.Linked).Should().HaveCount(2);
            plan.Of(SyncActionKind.CreatedLocal).Should().BeEmpty();
            plan.Of(SyncActionKind.Deferred).Should().HaveCount(2).And.Contain(a => a.RelativePath == "b.txt")
                .And.Contain(a => a.RelativePath == null && a.Title == "b" && a.Detail == "b.txt を読めるまで最大 2 分待ち、同じ内容でなければファイルを作ります",
                    "確認の画面で、どのメモを待ち、そのあとどうするか分かるようにする");

            (await engine.SyncOnceAsync(dryRun: false)).Of(SyncActionKind.Linked).Should().HaveCount(2);
            var gets = _remote.GetCount;
            (await engine.SyncOnceAsync(dryRun: false)).Actions.Should().HaveCount(2).And.OnlyContain(a => a.Kind == SyncActionKind.Deferred);
            _remote.GetCount.Should().Be(gets, "比べるファイルが無ければ、待っている間に本文を読み直さない");
        }

        (await engine.SyncOnceAsync(dryRun: false)).Actions.Should().ContainSingle().Which.Should()
            .Match<SyncAction>(a => a.Kind == SyncActionKind.Linked && a.RelativePath == "b.txt");
        LocalFiles().Should().Equal("a.txt", "b.txt", "c.txt");
        _remote.Uuids.Should().HaveCount(3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 改名したファイルが使用中なら_削除とみなさず_読めたら改名とiPhoneの編集を反映する(bool propagateLocalDeletes)
    {
        WriteLocal("a.txt", "a");
        WriteLocal("b.txt", "b");
        await SyncAsync();
        var uuid = UuidOf("a.txt");
        File.Move(LocalPath("a.txt"), LocalPath("a2.txt"));
        _remote.SimulateEdit(uuid, "a\niPhone");
        var engine = CreateEngine(propagateLocalDeletes);

        using (Lock("a2.txt"))
        {
            var waiting = await engine.SyncOnceAsync(dryRun: false);
            waiting.Actions.Should().HaveCount(2).And.OnlyContain(a => a.Kind == SyncActionKind.Deferred);
            waiting.Actions.Should().Contain(a => a.RelativePath == "a.txt" && a.Detail!.Contains("a2.txt"));
        }

        (await engine.SyncOnceAsync(dryRun: false)).Actions.Select(a => a.Kind).Should().Equal(SyncActionKind.Renamed, SyncActionKind.UpdatedLocal);
        ReadLocal("a2.txt").Should().Be("a\r\niPhone");
        UuidOf("a2.txt").Should().Be(uuid);
        _remote.Uuids.Should().HaveCount(2);
        _remote.Trash.Should().BeEmpty();
    }

    [Fact]
    public async Task 使用中のファイルのほかに比べるファイルが無くても_調べるだけの同期では_待つメモの題名を出す()
    {
        WriteLocal("a.txt", "a");
        _remote.SimulateNewNote("メモの題名\n本文");

        using (Lock("a.txt"))
        {
            (await CreateEngine().SyncOnceAsync(dryRun: true)).Of(SyncActionKind.Deferred).Should().Contain(a => a.Title == "メモの題名");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 対応していない文字コードのファイルを改名して使用中でも_読めたら改名とみなす(bool propagateLocalDeletes)
    {
        WriteLocal("a.txt", "a");
        WriteLocal("b.txt", "b");
        await SyncAsync();
        var uuid = UuidOf("a.txt");
        var engine = CreateEngine(propagateLocalDeletes);
        File.WriteAllBytes(LocalPath("a.txt"), Encoding.GetEncoding(1252).GetBytes("café au lait\r\n"));
        await engine.SyncOnceAsync(dryRun: false);
        File.Move(LocalPath("a.txt"), LocalPath("a2.txt"));

        using (Lock("a2.txt"))
        {
            // 待つ間に何回同期しても、改名を見分ける手がかりを忘れない
            await engine.SyncOnceAsync(dryRun: false);
            (await engine.SyncOnceAsync(dryRun: false)).Actions.Should().HaveCount(2).And.OnlyContain(a => a.Kind == SyncActionKind.Deferred);
        }

        (await engine.SyncOnceAsync(dryRun: false)).Actions.Select(a => a.Kind).Should().Equal(SyncActionKind.UnsupportedEncoding, SyncActionKind.Renamed);
        UuidOf("a2.txt").Should().Be(uuid);
        _remote.Trash.Should().BeEmpty();
        // 改名し終わったら、元の名前は忘れる (同じ名前のファイルができたら、新しく見つけたとして知らせる)
        await engine.SyncOnceAsync(dryRun: false);
        File.WriteAllBytes(LocalPath("a.txt"), Encoding.GetEncoding(1252).GetBytes("thé\r\n"));
        (await engine.SyncOnceAsync(dryRun: false)).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.UnsupportedEncoding && a.RelativePath == "a.txt");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 対応していない文字コードのファイルが一時的に使用中になっても_もう一度は知らせない(bool isLinked)
    {
        if (isLinked)
        {
            WriteLocal("a.txt", "a");
            await SyncAsync();
        }
        File.WriteAllBytes(LocalPath("a.txt"), Encoding.GetEncoding(1252).GetBytes("café au lait\r\n"));
        var engine = CreateEngine();
        (await engine.SyncOnceAsync(dryRun: false)).Of(SyncActionKind.UnsupportedEncoding).Should().ContainSingle();

        using (Lock("a.txt"))
        {
            await engine.SyncOnceAsync(dryRun: false);
        }

        (await engine.SyncOnceAsync(dryRun: false)).Of(SyncActionKind.UnsupportedEncoding).Should().BeEmpty();
        // UTF-8 で保存し直してから、また対応していない文字コードにしたら、知らせる
        WriteLocal("a.txt", "a");
        WriteLocal("b.txt", "b");
        using (Lock("b.txt"))
        {
            await engine.SyncOnceAsync(dryRun: false);
        }
        File.WriteAllBytes(LocalPath("a.txt"), Encoding.GetEncoding(1252).GetBytes("café au lait\r\n"));
        (await engine.SyncOnceAsync(dryRun: false)).Of(SyncActionKind.UnsupportedEncoding).Should().ContainSingle();
    }

    [Theory]
    [InlineData(1, 25, 10, 21)]
    [InlineData(9, 8, 2, 5, 8)]
    public async Task 使用中のファイルが入れ替わり続けても_続けて10分待ったら_待たずに削除と新しいメモを反映する(int intervalMinutes, int lastRound, params int[] expected)
    {
        WriteLocal("a.txt", "a");
        await SyncAsync();
        File.Delete(LocalPath("a.txt"));
        var engine = CreateEngine();
        var progressed = new List<int>();

        // 同期のたびに、別の新しいファイルが使用中になる
        for (var round = 0; round <= lastRound; round++)
        {
            var uuid = _remote.SimulateNewNote($"メモ{round}");
            WriteLocal($"log{round}.txt", $"ログ{round}");
            using (Lock($"log{round}.txt"))
            {
                await engine.SyncOnceAsync(dryRun: false);
            }
            if (_state.GetAll().Any(e => e.NoteUuid == uuid))
            {
                progressed.Add(round);
            }
            _time.Advance(TimeSpan.FromMinutes(intervalMinutes));
        }

        progressed.Should().Equal(expected);
        _state.GetAll().Single(e => e.RelativePath == "a.txt").IsDeleted.Should().BeTrue();
    }

    [Fact]
    public async Task 待っていた同期のあと長くあいても_次の同期で別のファイルが使用中なら待つ()
    {
        WriteLocal("a.txt", "a");
        await SyncAsync();
        WriteLocal("n1.txt", "n1");
        var engine = CreateEngine(propagateLocalDeletes: true);
        using (Lock("n1.txt"))
        {
            (await engine.SyncOnceAsync(dryRun: false)).Actions.Should().ContainSingle().Which.Kind.Should().Be(SyncActionKind.Deferred);
        }

        // スリープや接続の失敗で、しばらく同期できなかった
        _time.Advance(TimeSpan.FromMinutes(10));
        File.Move(LocalPath("a.txt"), LocalPath("a2.txt"));
        _remote.SimulateNewNote("メモ");
        WriteLocal("メモ.txt", "メモ");
        using (Lock("a2.txt"))
        using (Lock("メモ.txt"))
        {
            var report = await engine.SyncOnceAsync(dryRun: false);

            report.Of(SyncActionKind.Deferred).Should().HaveCount(4);
            report.Actions.Except(report.Of(SyncActionKind.Deferred)).Should().ContainSingle(a => a.Kind == SyncActionKind.CreatedRemote && a.RelativePath == "n1.txt");
        }

        var after = await engine.SyncOnceAsync(dryRun: false);
        after.Actions.Select(a => a.Kind).Should().BeEquivalentTo([SyncActionKind.Renamed, SyncActionKind.Linked]);
        _remote.Trash.Should().BeEmpty();
    }

    [Fact]
    public async Task 開いたままのファイルを待つのをやめたあとも_別のファイルが使用中になったら待つ()
    {
        WriteLocal("a.txt", "a");
        await SyncAsync();
        WriteLocal("log.txt", "開いたまま");
        var engine = CreateEngine(propagateLocalDeletes: true);
        using var log = Lock("log.txt");
        for (var minute = 0; minute < 15; minute++)
        {
            await engine.SyncOnceAsync(dryRun: false);
            _time.Advance(TimeSpan.FromMinutes(1));
        }

        File.Move(LocalPath("a.txt"), LocalPath("a2.txt"));
        using (Lock("a2.txt"))
        {
            (await engine.SyncOnceAsync(dryRun: false)).Actions.Should().HaveCount(3).And.OnlyContain(a => a.Kind == SyncActionKind.Deferred);
        }
        (await engine.SyncOnceAsync(dryRun: false)).Of(SyncActionKind.Renamed).Should().ContainSingle();
        _remote.Trash.Should().BeEmpty();
    }

    [Fact]
    public async Task 対応付けの無いファイルが使用中のままなら_2分たったら_待たずに削除と新しいメモを反映する()
    {
        WriteLocal("a.txt", "a");
        await SyncAsync();
        WriteLocal("log.txt", "開いたまま");
        File.Delete(LocalPath("a.txt"));
        _remote.SimulateNewNote("新しいメモ");
        var engine = CreateEngine();

        using (Lock("log.txt"))
        {
            // 調べるだけの同期では、2 分も合計の 10 分も測り始めない (初回の同期の確認の画面を開いている時間を含めないため)
            await engine.SyncOnceAsync(dryRun: true);
            _time.Advance(TimeSpan.FromMinutes(9));
            (await engine.SyncOnceAsync(dryRun: false)).Actions.Should().HaveCount(3).And.OnlyContain(a => a.Kind == SyncActionKind.Deferred);
            // 時計を合わせ直しても、待つ時間は変わらない
            _time.AdjustClock(TimeSpan.FromHours(-1));
            _time.Advance(TimeSpan.FromSeconds(119));
            (await engine.SyncOnceAsync(dryRun: false)).Actions.Should().HaveCount(3).And.OnlyContain(a => a.Kind == SyncActionKind.Deferred);
            _time.Advance(TimeSpan.FromSeconds(1));

            var report = await engine.SyncOnceAsync(dryRun: false);

            report.Of(SyncActionKind.LocalDeleteNotPropagated).Should().ContainSingle(a => a.RelativePath == "a.txt");
            report.Of(SyncActionKind.CreatedLocal).Should().ContainSingle(a => a.RelativePath == "新しいメモ.txt");
            report.Of(SyncActionKind.Deferred).Should().ContainSingle(a => a.RelativePath == "log.txt");
        }

        // 一度使用中でなくなったら、次に同じ名前のファイルが使用中になったときは、また待つ
        File.Delete(LocalPath("log.txt"));
        await engine.SyncOnceAsync(dryRun: false);
        WriteLocal("log.txt", "また開いた");
        _remote.SimulateNewNote("次のメモ");
        using (Lock("log.txt"))
        {
            (await engine.SyncOnceAsync(dryRun: false)).Actions.Should().HaveCount(2).And.OnlyContain(a => a.Kind == SyncActionKind.Deferred);
        }
    }

    [Fact]
    public async Task 対応付けのあるファイルが使用中でも_ほかの削除と新しいメモは待たずに反映する()
    {
        WriteLocal("a.txt", "a");
        WriteLocal("b.txt", "b");
        await SyncAsync();
        File.Delete(LocalPath("b.txt"));
        _remote.SimulateNewNote("新しいメモ");

        using (Lock("a.txt"))
        {
            var report = await SyncAsync();

            report.Of(SyncActionKind.Deferred).Should().ContainSingle(a => a.RelativePath == "a.txt");
            report.Of(SyncActionKind.LocalDeleteNotPropagated).Should().ContainSingle(a => a.RelativePath == "b.txt");
            report.Of(SyncActionKind.CreatedLocal).Should().ContainSingle(a => a.RelativePath == "新しいメモ.txt");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 一覧に出たファイルが_読む前に一時的に見えなくなっても_削除とみなさず_メモからファイルも作らない(bool isLinked)
    {
        WriteLocal("b.txt", "b");
        if (isLinked)
        {
            await SyncAsync(propagateLocalDeletes: true);
        }
        else
        {
            _remote.SimulateNewNote("b");
        }
        // 一覧の最初のファイルを読んだところで、b.txt が見えなくなる (ネットワーク ドライブが一瞬だけ切れたときと同じ)
        File.WriteAllBytes(LocalPath("a.txt"), Encoding.GetEncoding(1252).GetBytes("café au lait\r\n"));
        var away = Path.Combine(_root.Path, "b (外した)");
        var engine = CreateEngine(propagateLocalDeletes: true, logger: new ActionLogger(message =>
        {
            if (message.Contains("a.txt") && File.Exists(LocalPath("b.txt")))
            {
                File.Move(LocalPath("b.txt"), away);
            }
        }));

        var report = await engine.SyncOnceAsync(dryRun: false);

        report.Of(SyncActionKind.Deferred).Should().Contain(a => a.RelativePath == "b.txt");
        report.Actions.Should().OnlyContain(a => a.Kind == SyncActionKind.Deferred || a.Kind == SyncActionKind.UnsupportedEncoding);
        File.Move(away, LocalPath("b.txt"));
        (await SyncAsync(propagateLocalDeletes: true)).Actions.Where(a => a.Kind != SyncActionKind.UnsupportedEncoding).Select(a => a.Kind)
            .Should().Equal(isLinked ? [] : [SyncActionKind.Linked]);
        LocalFiles().Should().Equal("a.txt", "b.txt");
        _remote.Uuids.Should().ContainSingle();
        _remote.Trash.Should().BeEmpty();
    }

    [Fact]
    public async Task 隠しファイルと同じ内容のファイルがあっても_改名とみなさない()
    {
        WriteLocal("a.txt", "a");
        await SyncAsync();
        var uuid = UuidOf("a.txt");
        WriteLocal("写し.txt", "a");
        File.SetAttributes(LocalPath("a.txt"), FileAttributes.Hidden);

        var report = await SyncAsync(propagateLocalDeletes: true);

        report.Actions.Should().ContainSingle().Which.Kind.Should().Be(SyncActionKind.CreatedRemote);
        UuidOf("a.txt").Should().Be(uuid);
        UuidOf("写し.txt").Should().NotBe(uuid);
    }

    [Fact]
    public async Task 隠しファイルにしている間にメモが削除されても_対応付けを残し_戻してから数える()
    {
        WriteLocal("a.txt", "a");
        WriteLocal("b.txt", "b");
        await SyncAsync();
        _remote.SimulateDelete(UuidOf("a.txt"));
        File.SetAttributes(LocalPath("a.txt"), FileAttributes.Hidden);

        for (var i = 0; i < 3; i++)
        {
            (await SyncAsync()).Actions.Should().BeEmpty();
        }

        _state.GetAll().Should().OnlyContain(e => !e.IsDeleted);
        File.SetAttributes(LocalPath("a.txt"), FileAttributes.Normal);
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.RemoteMissing && a.RelativePath == "a.txt");
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.DeletedLocal && a.RelativePath == "a.txt");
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
        next.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.ReadOnlyDetected);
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
    public async Task 並んだ版にファイルと同じ内容のものがあれば_足さずにそれを残し_ほかをゴミ箱へ移す()
    {
        WriteLocal("a.txt", "a\r\n1");
        await SyncAsync();
        var uuid = UuidOf("a.txt");

        _remote.SimulateEditInProgress(uuid, "a\n2");
        _remote.SimulateEditInProgress(uuid, "a\n1");
        WriteLocal("a.txt", "a\r\n2");
        await SyncAsync();
        var merged = await SyncAsync();

        merged.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Merged);
        _remote.UpdateCount.Should().Be(0);
        _remote.VersionCount(uuid).Should().Be(1);
        _remote.TextOf(uuid).Should().Be("a\n2");
        _remote.Trash.Should().Equal((uuid, "a\n1"), (uuid, "a\n1"));
        (await SyncAsync()).Actions.Should().BeEmpty();
    }

    [Fact]
    public async Task 並んだ版がどれも前回の内容で_ファイルが編集されていたら_新しい版を足してまとめる()
    {
        WriteLocal("a.txt", "a\r\n1");
        await SyncAsync();
        var uuid = UuidOf("a.txt");

        _remote.SimulateEditInProgress(uuid, "a\n1");
        WriteLocal("a.txt", "a\r\n2");
        await SyncAsync();
        var merged = await SyncAsync();

        merged.Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Merged);
        _remote.UpdateCount.Should().Be(1);
        _remote.VersionCount(uuid).Should().Be(1);
        _remote.TextOf(uuid).Should().Be("a\n2");
        (await SyncAsync()).Actions.Should().BeEmpty();
    }

    [Fact]
    public async Task 競合を終える更新の返事が届かなくても_メモがファイルと同じ内容なら_次の同期で競合を終える()
    {
        var uuid = await StartConflictAsync();
        var files = LocalFiles();

        // 更新はサーバーでは済んだが、返事が届かなかったので、状態は競合したときのまま
        WriteLocal("a.txt", "a\r\nまとめた");
        _remote.SimulateEdit(uuid, "a\nまとめた");
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.ConflictResolved);

        _remote.UpdateCount.Should().Be(0);
        LocalFiles().Should().Equal(files);
        _remote.SimulateEdit(uuid, "a\niPhone で追記");
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.UpdatedLocal);
        ReadLocal("a.txt").Should().Be("a\r\niPhone で追記");
    }

    [Fact]
    public async Task 前のバージョンで競合中のまま残っていても_メモがファイルと同じ内容なら競合を終える()
    {
        var uuid = await StartConflictAsync();
        WriteLocal("a.txt", "a\r\nまとめた");
        _remote.SimulateEdit(uuid, "a\nまとめた");
        var entry = _state.GetAll().Single();
        entry.ConflictLocalHash = entry.ConflictRemoteHash = TextNormalizer.Hash("a\nまとめた");
        _state.Save(entry);

        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.ConflictResolved);

        _remote.UpdateCount.Should().Be(0);
        _state.GetAll().Single().IsInConflict.Should().BeFalse();
    }

    [Fact]
    public async Task 競合中に並んだ版がどれもファイルと同じ内容なら_足さずに1つにまとめて競合を終える()
    {
        var uuid = await StartConflictAsync();
        _remote.SimulateEdit(uuid, "a\nWindows");
        _remote.SimulateEditInProgress(uuid, "a\nWindows");
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Deferred);
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.ConflictResolved);

        _remote.UpdateCount.Should().Be(0);
        _remote.VersionCount(uuid).Should().Be(1);
        _remote.Trash.Should().Equal((uuid, "a\nWindows"));
        _state.GetAll().Single().IsInConflict.Should().BeFalse();
    }

    [Fact]
    public async Task 競合中の読み取り専用のメモは_並んだ版がファイルと同じ内容でも動かさない()
    {
        var uuid = await StartConflictAsync();
        _remote.SimulateEdit(uuid, "a\nWindows", readOnly: true);
        _remote.SimulateEditInProgress(uuid, "a\nWindows");
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Deferred);
        (await SyncAsync()).Actions.Should().ContainSingle().Which.Kind.Should().Be(SyncActionKind.ReadOnlyDetected);
        (await SyncAsync()).Actions.Should().BeEmpty();

        _remote.VersionCount(uuid).Should().Be(2);
        _remote.Trash.Should().BeEmpty();
        _state.GetAll().Single().IsInConflict.Should().BeTrue();

        // iPhone が古い版を片付けて 1 つに戻ったら、競合を終える
        _remote.SimulateFinishEdit(uuid);
        (await SyncAsync()).Actions.Should().ContainSingle().Which.Kind.Should().Be(SyncActionKind.ConflictResolved);
        _state.GetAll().Single().IsInConflict.Should().BeFalse();
        IsReadOnlyFile("a.txt").Should().BeTrue();
    }

    [Fact]
    public async Task 並んだ版の競合を終えた直後に_iPhoneの保存の途中に重なっても_待ってから比べる()
    {
        var uuid = await StartConflictAsync();
        _remote.SimulateEditInProgress(uuid, "a\niPhone 2");
        await SyncAsync();
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Conflict);
        WriteLocal("a.txt", "a\r\nまとめた");
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.ConflictResolved);

        _remote.SimulateEditInProgress(uuid, "a\niPhone 3");
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Deferred);
        _remote.SimulateFinishEdit(uuid);
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.UpdatedLocal);
    }

    /// <summary>a.txt を Windows と iPhone で別々に編集して、競合させる</summary>
    private async Task<string> StartConflictAsync()
    {
        WriteLocal("a.txt", "a\r\n元");
        await SyncAsync();
        var uuid = UuidOf("a.txt");
        WriteLocal("a.txt", "a\r\nWindows");
        _remote.SimulateEdit(uuid, "a\niPhone");
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Conflict);
        return uuid;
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
        (await SyncAsync()).Actions.Should().BeEmpty();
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ファイルとメモの両方を消したあとに作った同じ題名のメモは_別の名前のファイルにし_消したほうに巻き込まない(bool propagateLocalDeletes)
    {
        WriteLocal("買い物.txt", "買い物\r\n牛乳");
        WriteLocal("z.txt", "z");
        await SyncAsync();
        File.Delete(LocalPath("買い物.txt"));
        _remote.SimulateDelete(UuidOf("買い物.txt"));
        var created = _remote.SimulateNewNote("買い物\nパン");

        (await SyncAsync(dryRun: true, propagateLocalDeletes)).Actions.Should()
            .ContainSingle(a => a.Kind == SyncActionKind.CreatedLocal && a.RelativePath == "買い物 (2).txt");
        for (var i = 0; i < 4; i++)
        {
            await SyncAsync(propagateLocalDeletes: propagateLocalDeletes);
            LocalFiles().Should().Equal("z.txt", "買い物 (2).txt");
        }

        UuidOf("買い物 (2).txt").Should().Be(created);
        _state.GetAll().Where(e => !e.IsDeleted).Should().HaveCount(2);
        _remote.TextOf(created).Should().Be("買い物\nパン");
        _remote.Trash.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 対応付けの無いファイルの名前が同期の途中で変わっても_元の名前を同じ題名の新しいメモに使わない(bool isLinkedToReadOnlyNote)
    {
        WriteLocal("買い物.txt", "買い物\r\n牛乳");
        if (isLinkedToReadOnlyNote)
        {
            _remote.SimulateNewNote("買い物\n牛乳", readOnly: true);
        }
        _remote.SimulateNewNote("買い物\nパン");
        _remote.BeforeGet = () =>
        {
            _remote.BeforeGet = null;
            File.Move(LocalPath("買い物.txt"), LocalPath("古い買い物.txt"));
        };

        for (var i = 0; i < 3; i++)
        {
            await SyncAsync(propagateLocalDeletes: true);
        }

        _state.GetAll().Select(e => e.RelativePath).Should().BeEquivalentTo("古い買い物.txt", "買い物 (2).txt");
        LocalFiles().Should().Equal("古い買い物.txt", "買い物 (2).txt");
        _remote.Uuids.Select(_remote.TextOf).Should().BeEquivalentTo("買い物\n牛乳", "買い物\nパン");
        _remote.Trash.Should().BeEmpty();
    }

    [Fact]
    public async Task ファイルの削除が片付いたら_同じ題名の新しいメモは_元の名前のファイルにする()
    {
        WriteLocal("買い物.txt", "買い物\r\n牛乳");
        await SyncAsync();
        File.Delete(LocalPath("買い物.txt"));
        _remote.SimulateNewNote("買い物\nパン");

        (await SyncAsync()).Actions.Select(a => a.Kind).Should().BeEquivalentTo([SyncActionKind.LocalDeleteNotPropagated, SyncActionKind.CreatedLocal]);

        LocalFiles().Should().Equal("買い物.txt");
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
    public async Task 読み取り専用のメモと同じ内容のファイルがあれば_対応付けて属性を付け_試しの同期では変えない()
    {
        WriteLocal("a.txt", "写真\r\n説明");
        _remote.SimulateNewNote("写真\n説明", readOnly: true);

        foreach (var dryRun in new[] { true, false })
        {
            (await SyncAsync(dryRun)).Actions.Select(a => a.Kind).Should().Equal(SyncActionKind.Linked, SyncActionKind.ReadOnlyDetected);
            IsReadOnlyFile("a.txt").Should().Be(!dryRun);
        }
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

    [Fact]
    public async Task 読み取り専用のメモの競合は_ファイルをメモと同じ内容にして保存すると終わり_メモは変えない()
    {
        var uuid = await StartConflictAsync();
        _remote.SimulateEdit(uuid, "a\niPhone 2", readOnly: true);
        (await SyncAsync()).Actions.Select(a => a.Kind).Should().BeEquivalentTo([SyncActionKind.Conflict, SyncActionKind.ReadOnlyDetected]);
        // ファイルを直して競合を終えられるように、属性はまだ付けない
        IsReadOnlyFile("a.txt").Should().BeFalse();
        var files = LocalFiles();

        // 違う内容では終わらず、ファイルもメモもそのまま
        WriteLocal("a.txt", "a\r\nまとめた");
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.ReadOnlySkipped);
        ReadLocal("a.txt").Should().Be("a\r\nまとめた");
        _state.GetAll().Single().IsInConflict.Should().BeTrue();

        WriteLocal("a.txt", "a\r\niPhone 2");
        (await SyncAsync(dryRun: true)).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.ConflictResolved);
        IsReadOnlyFile("a.txt").Should().BeFalse();
        (await SyncAsync()).Actions.Should().ContainSingle().Which.Kind.Should().Be(SyncActionKind.ConflictResolved);
        _remote.UpdateCount.Should().Be(0);
        _remote.Trash.Should().BeEmpty();
        File.GetAttributes(LocalPath("a.txt")).Should().HaveFlag(FileAttributes.ReadOnly);

        // そのあとの iPhone の編集は、競合ファイルを増やさずに反映する
        _remote.SimulateEdit(uuid, "a\niPhone 3");
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.UpdatedLocal);
        ReadLocal("a.txt").Should().Be("a\r\niPhone 3");
        LocalFiles().Should().Equal(files);
    }

    [Fact]
    public async Task 読み取り専用のメモの競合は_ファイルを編集していなければ_版が1つに戻ったときに終えて反映する()
    {
        var uuid = await StartReadOnlyConflictAsync();
        var files = LocalFiles();
        _remote.SimulateFinishEdit(uuid);

        (await SyncAsync(dryRun: true)).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.UpdatedLocal);
        ReadLocal("写真.txt").Should().Be("写真\r\n1\r\n");
        _state.GetAll().Single().IsInConflict.Should().BeTrue();

        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.UpdatedLocal);
        ReadLocal("写真.txt").Should().Be("写真\r\n2\r\n");
        _state.GetAll().Single().IsInConflict.Should().BeFalse();

        // そのあとの iPhone の編集も、競合ファイルを増やさずに反映する
        _remote.SimulateEdit(uuid, "写真\n3");
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.UpdatedLocal);
        ReadLocal("写真.txt").Should().Be("写真\r\n3\r\n");
        LocalFiles().Should().Equal(files);
    }

    [Fact]
    public async Task 読み取り専用のメモの競合は_iPhoneで前回の内容に戻ったときも終わる()
    {
        var uuid = await StartReadOnlyConflictAsync();
        _remote.SimulateEdit(uuid, "写真\n1");

        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.ConflictResolved);

        _remote.UpdateCount.Should().Be(0);
        _state.GetAll().Single().IsInConflict.Should().BeFalse();
    }

    [Fact]
    public async Task 読み取り専用のメモの競合を終えて反映する直前にファイルが保存されたら_上書きせずに競合を続ける()
    {
        var uuid = await StartReadOnlyConflictAsync();
        var files = LocalFiles();
        _remote.SimulateFinishEdit(uuid);
        File.SetAttributes(LocalPath("写真.txt"), FileAttributes.Normal);
        _remote.BeforeGet = () => WriteLocal("写真.txt", "写真\r\nWindows");

        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Deferred);
        _remote.BeforeGet = null;
        _state.GetAll().Single().IsInConflict.Should().BeTrue();
        await SyncAsync();

        // もう競合ファイルに残した内容なので、同じ内容の競合ファイルを増やさない
        ReadLocal("写真.txt").Should().Be("写真\r\nWindows");
        LocalFiles().Should().Equal(files);
        _state.GetAll().Single().IsInConflict.Should().BeTrue();
    }

    [Fact]
    public async Task 普通のメモの競合は_ファイルを編集していなくても_版が1つに戻っただけでは終えない()
    {
        WriteLocal("a.txt", "a\r\n1");
        await SyncAsync();
        var uuid = UuidOf("a.txt");
        _remote.SimulateEditInProgress(uuid, "a\n2");
        await SyncAsync();
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Conflict);

        _remote.SimulateFinishEdit(uuid);
        (await SyncAsync()).Actions.Should().BeEmpty();

        ReadLocal("a.txt").Should().Be("a\r\n1");
        _state.GetAll().Single().IsInConflict.Should().BeTrue();
    }

    [Fact]
    public async Task 文を変えずに写真だけ足したときも_読み取り専用になったことを1回だけ知らせ_属性を付ける()
    {
        WriteLocal("a.txt", "a\r\n1");
        await SyncAsync();
        _remote.SimulateEdit(UuidOf("a.txt"), "a\n1", readOnly: true);

        (await SyncAsync(dryRun: true)).Actions.Should().ContainSingle().Which.Kind.Should().Be(SyncActionKind.ReadOnlyDetected);
        IsReadOnlyFile("a.txt").Should().BeFalse();
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.ReadOnlyDetected && a.RelativePath == "a.txt");
        IsReadOnlyFile("a.txt").Should().BeTrue();
        (await SyncAsync()).Actions.Should().BeEmpty();
        ReadLocal("a.txt").Should().Be("a\r\n1");
    }

    [Theory]
    [InlineData("a\n1", "a\r\nWindows", SyncActionKind.ReadOnlySkipped, false)]
    [InlineData("a\niPhone", "a\r\nWindows", SyncActionKind.Conflict, false)]
    [InlineData("a\n2", "a\r\n2", SyncActionKind.Merged, true)]
    public async Task ファイルも編集されていても_読み取り専用になったことを知らせ_メモと同じ内容のときだけ属性を付ける(
        string note, string file, SyncActionKind kind, bool isReadOnlyFile)
    {
        WriteLocal("a.txt", "a\r\n1");
        await SyncAsync();
        _remote.SimulateEdit(UuidOf("a.txt"), note, readOnly: true);
        WriteLocal("a.txt", file);

        (await SyncAsync()).Actions.Select(a => a.Kind).Should().BeEquivalentTo([kind, SyncActionKind.ReadOnlyDetected]);

        IsReadOnlyFile("a.txt").Should().Be(isReadOnlyFile);
        ReadLocal("a.txt").Should().Be(file);
        _remote.UpdateCount.Should().Be(0);
        (await SyncAsync()).Actions.Should().NotContain(a => a.Kind == SyncActionKind.ReadOnlyDetected);
    }

    [Fact]
    public async Task 版が並んでいる間に読み取り専用になったら_そこで1回だけ知らせ_属性は1つに戻ってから付ける()
    {
        WriteLocal("a.txt", "a\r\n1");
        await SyncAsync();
        var uuid = UuidOf("a.txt");
        _remote.SimulateEdit(uuid, "a\n1", readOnly: true);
        _remote.SimulateEditInProgress(uuid, "a\n1");

        (await SyncAsync()).Actions.Should().ContainSingle().Which.Kind.Should().Be(SyncActionKind.Deferred);
        (await SyncAsync()).Actions.Should().ContainSingle().Which.Kind.Should().Be(SyncActionKind.ReadOnlyDetected);
        IsReadOnlyFile("a.txt").Should().BeFalse();
        (await SyncAsync()).Actions.Should().BeEmpty();

        _remote.SimulateFinishEdit(uuid);
        (await SyncAsync()).Actions.Should().BeEmpty();
        IsReadOnlyFile("a.txt").Should().BeTrue();
    }

    [Fact]
    public async Task 並んだ版の古いほうだけが読み取り専用でも_ファイルの変更を反映しないので知らせる()
    {
        WriteLocal("a.txt", "a\r\n1");
        await SyncAsync();
        var uuid = UuidOf("a.txt");
        _remote.SimulateEdit(uuid, "a\n1", readOnly: true);
        _remote.SimulateEditInProgress(uuid, "a\n1", readOnly: false);
        await SyncAsync();
        (await SyncAsync()).Actions.Should().ContainSingle().Which.Kind.Should().Be(SyncActionKind.ReadOnlyDetected);

        // 普通の版だけが残ったら、普通のメモに戻る
        _remote.SimulateFinishEdit(uuid);
        WriteLocal("a.txt", "a\r\n2");
        (await SyncAsync()).Actions.Should().ContainSingle().Which.Kind.Should().Be(SyncActionKind.UpdatedRemote);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 文を変えずに写真だけ消したら_読み取り専用の属性を外し_ファイルの変更をメモに反映する(bool multipleVersions)
    {
        var uuid = _remote.SimulateNewNote("写真\n1", readOnly: true);
        await SyncAsync();
        _remote.SimulateEdit(uuid, "写真\n1", readOnly: false);
        if (multipleVersions)
        {
            _remote.SimulateEditInProgress(uuid, "写真\n1");
            await SyncAsync();
        }

        (await SyncAsync(dryRun: true)).Actions.Should().NotContain(a => a.Kind == SyncActionKind.ReadOnlyDetected);
        IsReadOnlyFile("写真.txt").Should().BeTrue();
        (await SyncAsync()).Actions.Should().NotContain(a => a.Kind == SyncActionKind.ReadOnlyDetected);
        IsReadOnlyFile("写真.txt").Should().BeFalse();

        WriteLocal("写真.txt", "写真\r\n2");
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.UpdatedRemote);
        _remote.TextOf(uuid).Should().Be("写真\n2");
    }

    [Theory]
    [InlineData("写真\n2", "写真\r\n1", SyncActionKind.UpdatedLocal)]
    [InlineData("写真\n1", "写真\r\nWindows", SyncActionKind.UpdatedRemote)]
    [InlineData("写真\n2", "写真\r\nWindows", SyncActionKind.Conflict)]
    public async Task 普通のメモに戻ったら_文が変わっていても_読み取り専用の属性を外す(string note, string file, SyncActionKind kind)
    {
        var uuid = _remote.SimulateNewNote("写真\n1", readOnly: true);
        await SyncAsync();
        File.SetAttributes(LocalPath("写真.txt"), FileAttributes.Normal);
        WriteLocal("写真.txt", file);
        File.SetAttributes(LocalPath("写真.txt"), FileAttributes.ReadOnly);
        _remote.SimulateEdit(uuid, note, readOnly: false);

        (await SyncAsync()).Actions.Should().ContainSingle().Which.Kind.Should().Be(kind);

        IsReadOnlyFile("写真.txt").Should().BeFalse();
    }

    [Fact]
    public async Task 普通のメモの競合を終えるときは_利用者が付けた読み取り専用の属性を変えない()
    {
        await StartConflictAsync();
        WriteLocal("a.txt", "a\r\nまとめた");
        File.SetAttributes(LocalPath("a.txt"), FileAttributes.ReadOnly);

        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.ConflictResolved);

        IsReadOnlyFile("a.txt").Should().BeTrue();
    }

    [Fact]
    public async Task 競合中に読み取り専用になったメモは_試しの同期では知らせるだけで_終えるときに属性を付ける()
    {
        await StartConflictAsync();
        _remote.SimulateEdit(UuidOf("a.txt"), "a\n写真", readOnly: true);
        WriteLocal("a.txt", "a\r\n写真");

        (await SyncAsync(dryRun: true)).Actions.Select(a => a.Kind).Should().BeEquivalentTo([SyncActionKind.ConflictResolved, SyncActionKind.ReadOnlyDetected]);
        IsReadOnlyFile("a.txt").Should().BeFalse();

        (await SyncAsync()).Actions.Select(a => a.Kind).Should().BeEquivalentTo([SyncActionKind.ConflictResolved, SyncActionKind.ReadOnlyDetected]);
        IsReadOnlyFile("a.txt").Should().BeTrue();
    }

    [Fact]
    public async Task 読み取り専用の属性が付いていないファイルには_iPhoneで編集されるまで付け直さない()
    {
        WriteLocal("a.txt", "a\r\n1");
        await SyncAsync();
        var uuid = UuidOf("a.txt");
        _remote.SimulateEdit(uuid, "a\n1", readOnly: true);
        WriteLocal("a.txt", "a\r\nWindows");
        for (var i = 0; i < 2; i++)
        {
            (await SyncAsync()).Actions.Should().Contain(a => a.Kind == SyncActionKind.ReadOnlySkipped);
            IsReadOnlyFile("a.txt").Should().BeFalse("違う内容のファイルは、直せるようにしておく");
        }

        // 属性は目印なので、メモと同じ内容に戻しても付けない
        WriteLocal("a.txt", "a\r\n1");
        (await SyncAsync()).Actions.Should().BeEmpty();
        IsReadOnlyFile("a.txt").Should().BeFalse();

        _remote.SimulateEdit(uuid, "a\n2");
        (await SyncAsync()).Actions.Should().ContainSingle().Which.Kind.Should().Be(SyncActionKind.UpdatedLocal);
        IsReadOnlyFile("a.txt").Should().BeTrue();

        // 利用者が外した属性も、そのままにする
        File.SetAttributes(LocalPath("a.txt"), FileAttributes.Normal);
        (await SyncAsync()).Actions.Should().BeEmpty();
        IsReadOnlyFile("a.txt").Should().BeFalse();
    }

    [Theory]
    [InlineData(SyncActionKind.Linked, false)]
    [InlineData(SyncActionKind.Linked, true)]
    [InlineData(SyncActionKind.ReadOnlyDetected, false)]
    [InlineData(SyncActionKind.ReadOnlyDetected, true)]
    [InlineData(SyncActionKind.ConflictResolved, false)]
    [InlineData(SyncActionKind.ConflictResolved, true)]
    public async Task 属性を付ける前に利用者がファイルを保存したら_付けずに同期を続け_元に戻して名前を変えても見分ける(SyncActionKind kind, bool isRestoredAndRenamed)
    {
        var same = "a\r\n1";
        if (kind == SyncActionKind.Linked)
        {
            WriteLocal("a.txt", same);
            _remote.SimulateNewNote("a\n1", readOnly: true);
        }
        else if (kind == SyncActionKind.ReadOnlyDetected)
        {
            WriteLocal("a.txt", same);
            await SyncAsync();
            _remote.SimulateEdit(UuidOf("a.txt"), "a\n1", readOnly: true);
        }
        else
        {
            same = "a\r\n写真";
            await StartConflictAsync();
            _remote.SimulateEdit(UuidOf("a.txt"), "a\n写真", readOnly: true);
            WriteLocal("a.txt", same);
        }

        _remote.BeforeGet = () => WriteLocal("a.txt", "a\r\n書きかけ");
        (await SyncAsync()).Actions.Should().Contain(a => a.Kind == kind);
        _remote.BeforeGet = null;
        IsReadOnlyFile("a.txt").Should().BeFalse();
        ReadLocal("a.txt").Should().Be("a\r\n書きかけ");

        if (isRestoredAndRenamed)
        {
            WriteLocal("a.txt", same);
            File.Move(LocalPath("a.txt"), LocalPath("b.txt"));
        }
        (await SyncAsync(propagateLocalDeletes: true)).Actions.Should().ContainSingle()
            .Which.Kind.Should().Be(isRestoredAndRenamed ? SyncActionKind.Renamed : SyncActionKind.ReadOnlySkipped);
        _remote.Trash.Should().BeEmpty();
        _remote.Uuids.Should().ContainSingle();
    }

    [Theory]
    [InlineData("使用中")]
    [InlineData("対応していない文字コード")]
    [InlineData("正規化できない文字")]
    public async Task 読み取り専用のメモを対応付ける途中でファイルを読めなくなっても_対応付け_ファイルもメモも重ねて作らない(string reason)
    {
        WriteLocal("a.txt", "a\r\n1");
        _remote.SimulateNewNote("a\n1", readOnly: true);
        FileStream? locked = null;
        _remote.BeforeGet = () =>
        {
            if (reason == "使用中")
            {
                locked = Lock("a.txt");
            }
            else if (reason == "対応していない文字コード")
            {
                File.WriteAllBytes(LocalPath("a.txt"), Encoding.GetEncoding(1252).GetBytes("résumé"));
            }
            else
            {
                WriteLocal("a.txt", "a\uFFFE");
            }
        };

        try
        {
            (await SyncAsync()).Actions.Select(a => a.Kind).Should().Equal(SyncActionKind.Linked, SyncActionKind.ReadOnlyDetected);
            _remote.BeforeGet = null;
            // 読めない間は、そのファイルだけを次の同期に回すか、エラーにする
            await CreateEngine().SyncOnceAsync(dryRun: false);
        }
        finally
        {
            locked?.Dispose();
        }
        WriteLocal("a.txt", "a\r\n1");
        (await SyncAsync()).Actions.Should().BeEmpty();

        LocalFiles().Should().Equal("a.txt");
        _remote.Uuids.Should().ContainSingle();
        _state.GetAll().Should().ContainSingle();
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task 並んだ版の競合ファイルを作れない間は_読み取り専用になったことを知らせず_作れたときに1回だけ知らせる()
    {
        WriteLocal("a.txt", "a\r\n1");
        await SyncAsync();
        var uuid = UuidOf("a.txt");
        _remote.SimulateEdit(uuid, "a\n2", readOnly: true);
        _remote.SimulateEditInProgress(uuid, "a\n3");
        await SyncAsync();

        using (DenyOnSyncFolder(FileSystemRights.CreateFiles))
        {
            for (var i = 0; i < 2; i++)
            {
                (await CreateEngine().SyncOnceAsync(dryRun: false)).Actions.Should().ContainSingle().Which.Kind.Should().Be(SyncActionKind.Error);
            }
        }

        (await SyncAsync()).Actions.Select(a => a.Kind).Should()
            .BeEquivalentTo([SyncActionKind.Conflict, SyncActionKind.Conflict, SyncActionKind.ReadOnlyDetected]);
        (await SyncAsync()).Actions.Should().BeEmpty();
    }

    [Theory]
    [InlineData(SyncActionKind.Linked)]
    [InlineData(SyncActionKind.CreatedLocal)]
    [InlineData(SyncActionKind.UpdatedLocal)]
    [InlineData(SyncActionKind.ReadOnlyDetected)]
    [SupportedOSPlatform("windows")]
    public async Task 属性を変えられない場所でも_読み取り専用のメモの同期を続ける(SyncActionKind kind)
    {
        var isTracked = kind is SyncActionKind.UpdatedLocal or SyncActionKind.ReadOnlyDetected;
        if (kind != SyncActionKind.CreatedLocal)
        {
            WriteLocal("写真.txt", "写真\r\n1");
        }
        if (isTracked)
        {
            await SyncAsync();
            _remote.SimulateEdit(UuidOf("写真.txt"), kind == SyncActionKind.UpdatedLocal ? "写真\n2" : "写真\n1", readOnly: true);
        }
        else
        {
            _remote.SimulateNewNote("写真\n1", readOnly: true);
        }

        using (DenyOnSyncFolder(FileSystemRights.WriteAttributes, InheritanceFlags.ObjectInherit, PropagationFlags.InheritOnly))
        {
            (await SyncAsync()).Actions.Select(a => a.Kind).Distinct().Should().BeEquivalentTo(new[] { kind, SyncActionKind.ReadOnlyDetected }.Distinct());
            (await SyncAsync()).Actions.Should().BeEmpty();
            LocalFiles().Should().Equal("写真.txt");
            IsReadOnlyFile("写真.txt").Should().BeFalse();
            _state.GetAll().Should().ContainSingle(e => e.IsReadOnly);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 属性を付ける前にフォルダーが見えなくなっても_済んだ分を記録し_戻ったら続きから同期する(bool isTracked)
    {
        WriteLocal("a.txt", "a\r\n1");
        if (isTracked)
        {
            await SyncAsync();
            _remote.SimulateEdit(UuidOf("a.txt"), "a\n1", readOnly: true);
        }
        else
        {
            _remote.SimulateNewNote("a\n1", readOnly: true);
        }
        var moved = _syncFolder + " (見えない)";
        _remote.BeforeGet = () => Directory.Move(_syncFolder, moved);

        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.ReadOnlyDetected);
        _remote.BeforeGet = null;
        Directory.Move(moved, _syncFolder);

        (await SyncAsync(propagateLocalDeletes: true)).Actions.Should().BeEmpty();
        LocalFiles().Should().Equal("a.txt");
        WriteLocal("a.txt", "a\r\nWindows");
        (await SyncAsync()).Actions.Should().ContainSingle().Which.Kind.Should().Be(SyncActionKind.ReadOnlySkipped);
        _remote.UpdateCount.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 属性を付ける前にファイルが無くなったら_次の同期で_普通のメモと同じように_ファイルの削除として扱う(bool isTracked)
    {
        WriteLocal("a.txt", "a\r\n1");
        if (isTracked)
        {
            await SyncAsync();
            _remote.SimulateEdit(UuidOf("a.txt"), "a\n1", readOnly: true);
        }
        else
        {
            _remote.SimulateNewNote("a\n1", readOnly: true);
        }
        _remote.BeforeGet = () => File.Delete(LocalPath("a.txt"));

        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.ReadOnlyDetected);
        _remote.BeforeGet = null;

        (await SyncAsync()).Actions.Should().ContainSingle().Which.Kind.Should().Be(SyncActionKind.LocalDeleteNotPropagated);
        _remote.Uuids.Should().ContainSingle();
    }

    [Theory]
    [InlineData(typeof(NoteStoreConnectionException))]
    [InlineData(typeof(OperationCanceledException))]
    [InlineData(typeof(DirectoryNotFoundException))]
    public async Task 途中で打ち切っても_それまでにしたことは結果に残り_次の同期でもう一度知らせるものは残らない(Type failure)
    {
        WriteLocal("a.txt", "a\r\n1");
        WriteLocal("b.txt", "b\r\n1");
        WriteLocal("c.txt", "c\r\n1");
        await SyncAsync();
        _remote.SimulateEdit(UuidOf("a.txt"), "a\niPhone", readOnly: true);
        WriteLocal("a.txt", "a\r\nWindows");
        _remote.SimulateEditInProgress(UuidOf("b.txt"), "b\n2");
        _remote.SimulateEdit(UuidOf("c.txt"), "c\n2");
        File.WriteAllBytes(LocalPath("d.txt"), Encoding.GetEncoding(1252).GetBytes("résumé"));
        WriteLocal("e.txt", "e\uFFFE");
        using var stop = new CancellationTokenSource();
        var moved = _syncFolder + " (見えない)";
        var reads = 0;
        _remote.BeforeGet = () =>
        {
            if (++reads != 2)
            {
                return;
            }
            if (failure == typeof(DirectoryNotFoundException))
            {
                Directory.Move(_syncFolder, moved);
                return;
            }
            if (failure == typeof(OperationCanceledException))
            {
                stop.Cancel();
                stop.Token.ThrowIfCancellationRequested();
            }
            throw new NoteStoreConnectionException("切断", new IOException(), isAuthenticationFailure: false);
        };
        var engine = CreateEngine();
        var report = new SyncReport(dryRun: false);

        (await engine.Invoking(e => e.SyncOnceAsync(report, stop.Token)).Should().ThrowAsync<Exception>()).Which.Should().BeOfType(failure);
        if (Directory.Exists(moved))
        {
            Directory.Move(moved, _syncFolder);
        }

        report.Actions.Select(a => a.Kind).Should().Equal(SyncActionKind.Error, SyncActionKind.Conflict, SyncActionKind.ReadOnlyDetected);
        (await engine.SyncOnceAsync(dryRun: false)).Actions.Select(a => a.Kind).Should()
            .BeEquivalentTo([SyncActionKind.Error, SyncActionKind.UnsupportedEncoding, SyncActionKind.Deferred, SyncActionKind.UpdatedLocal]);
    }

    /// <summary>自分に、同期フォルダーでの操作を許さない。戻り値を破棄すると元に戻す</summary>
    [SupportedOSPlatform("windows")]
    private DeniedAccess DenyOnSyncFolder(FileSystemRights rights, InheritanceFlags inheritance = InheritanceFlags.None, PropagationFlags propagation = PropagationFlags.None) =>
        new(new DirectoryInfo(_syncFolder), new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, rights, inheritance, propagation, AccessControlType.Deny));

    [SupportedOSPlatform("windows")]
    private sealed class DeniedAccess : IDisposable
    {
        private readonly DirectoryInfo _folder;
        private readonly FileSystemAccessRule _rule;

        public DeniedAccess(DirectoryInfo folder, FileSystemAccessRule rule)
        {
            (_folder, _rule) = (folder, rule);
            var security = folder.GetAccessControl();
            security.AddAccessRule(rule);
            folder.SetAccessControl(security);
        }

        public void Dispose()
        {
            var security = _folder.GetAccessControl();
            security.RemoveAccessRule(_rule);
            _folder.SetAccessControl(security);
        }
    }

    private bool IsReadOnlyFile(string name) => File.GetAttributes(LocalPath(name)).HasFlag(FileAttributes.ReadOnly);

    /// <summary>Windows では何もせず、読み取り専用のメモの版が長く並んだだけで競合させる</summary>
    private async Task<string> StartReadOnlyConflictAsync()
    {
        var uuid = _remote.SimulateNewNote("写真\n1", readOnly: true);
        await SyncAsync();
        _remote.SimulateEditInProgress(uuid, "写真\n2");
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Deferred);
        (await SyncAsync()).Actions.Should().ContainSingle(a => a.Kind == SyncActionKind.Conflict);
        return uuid;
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
