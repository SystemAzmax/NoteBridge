using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using NoteBridge.Core.Conversion;
using NoteBridge.Core.Local;

namespace NoteBridge.Core.Tests;

public sealed class LocalFolderStoreTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly List<string> _retired = [];
    private readonly LocalFolderStore _store;

    public LocalFolderStoreTests()
    {
        _store = new LocalFolderStore(_folder.Path, [".txt", ".md"], TextFileFormat.ForNewFile("utf-8", "CRLF"), historyGenerations: 2,
            retireHistoryFile: path => { _retired.Add(path); File.Delete(path); });
    }

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void 対象の拡張子だけを一覧にし_一時ファイルや隠しファイルや競合ファイルは除く()
    {
        foreach (var name in new[] { "a.txt", "b.md", "c.docx", "~d.txt", ".~lock.e.txt", "f.tmp", "g (iPhone 競合 2026-12-08 1420).txt" })
        {
            File.WriteAllText(_folder.File(name), "x");
        }
        File.WriteAllText(_folder.File("hidden.txt"), "x");
        File.SetAttributes(_folder.File("hidden.txt"), FileAttributes.Hidden);
        Directory.CreateDirectory(_folder.File("sub"));
        File.WriteAllText(Path.Combine(_folder.File("sub"), "sub.txt"), "x");

        _store.ListFiles().Should().Equal("a.txt", "b.md");
    }

    [Fact]
    public void 同期するファイルを選んだら_選んだ対象のファイルだけを一覧にする()
    {
        foreach (var name in new[] { "a.txt", "b.md", "c.txt", "d.docx" })
        {
            File.WriteAllText(_folder.File(name), "x");
        }
        var store = new LocalFolderStore(_folder.Path, [".txt", ".md"], TextFileFormat.ForNewFile("utf-8", "CRLF"), 2,
            selectedFiles: ["A.TXT", "c.txt", "d.docx", "無い.txt"]);

        store.SelectsAllFiles.Should().BeFalse();
        store.ListFiles().Should().Equal("a.txt", "c.txt");
        store.IsTargetName("b.md").Should().BeFalse("選んでいないファイルの保存は検知しない");
        store.IsTargetName("c.txt").Should().BeTrue();
        _store.SelectsAllFiles.Should().BeTrue();
        _store.IsSelected("b.md").Should().BeTrue();
    }

    [Theory]
    [InlineData("utf-8", false, "\r\n")]
    [InlineData("utf-8", true, "\n")]
    [InlineData("shift_jis", false, "\r\n")]
    [InlineData("utf-16", true, "\r\n")]
    public void 書き換えても文字コードとBOMと改行と最後の改行を保つ(string encodingName, bool bom, string newLine)
    {
        var encoding = encodingName == "shift_jis" ? TextFileFormat.ShiftJis : Encoding.GetEncoding(encodingName);
        var original = $"元の内容{newLine}2行目{newLine}";
        var preamble = bom ? encoding.GetPreamble() : [];
        File.WriteAllBytes(_folder.File("a.txt"), [.. preamble, .. encoding.GetBytes(original)]);

        var read = _store.Read("a.txt")!;
        read.Text.Should().Be("元の内容\n2行目");

        _store.Overwrite("a.txt", "新しい内容\n2行目\n日本語 ①");

        var expected = $"新しい内容{newLine}2行目{newLine}日本語 ①{newLine}";
        File.ReadAllBytes(_folder.File("a.txt")).Should().Equal([.. preamble, .. encoding.GetBytes(expected)]);
    }

    [Fact]
    public void BOMの無いShiftJISのファイルを読める()
    {
        File.WriteAllBytes(_folder.File("sjis.txt"), TextFileFormat.ShiftJis.GetBytes("日本語のファイル\r\n"));

        var file = _store.Read("sjis.txt")!;

        file.Text.Should().Be("日本語のファイル");
        file.Format.Encoding.CodePage.Should().Be(932);
        file.Format.HasBom.Should().BeFalse();
    }

    [Theory]
    [InlineData("牛乳😄")]
    [InlineData("10時〜12時")] // U+301C (iPhone の日本語キーボードの「〜」)
    [InlineData("♡ café")]
    [InlineData("¥100")]
    [InlineData("か\u3099")] // 濁点が別の文字
    [InlineData("\uF8FF")]
    public void ShiftJISのファイルに書けない文字があれば_BOM付きのUTF8に変えて書く(string line)
    {
        File.WriteAllBytes(_folder.File("sjis.txt"), TextFileFormat.ShiftJis.GetBytes("題\n元の内容\n"));

        _store.Overwrite("sjis.txt", "題\n" + line);

        File.ReadAllBytes(_folder.File("sjis.txt")).Should().Equal([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes($"題\n{line}\n")]);
        _store.Read("sjis.txt")!.Text.Should().Be("題\n" + line);
    }

    [Fact]
    public void 新しいファイルの文字コードで書けない文字があれば_BOM付きのUTF8で作る()
    {
        var store = new LocalFolderStore(_folder.Path, [".txt"], TextFileFormat.ForNewFile("shift_jis", "CRLF"), 2);

        store.CreateNew("書ける", ".txt", "題\n①②");
        store.CreateNew("書けない", ".txt", "題\n😄");

        File.ReadAllBytes(_folder.File("書ける.txt")).Should().Equal(TextFileFormat.ShiftJis.GetBytes("題\r\n①②\r\n"));
        File.ReadAllBytes(_folder.File("書けない.txt")).Should().Equal([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("題\r\n😄\r\n")]);
    }

    [Fact]
    public void ShiftJISの半角カナだけでUTF8と読み違える内容も_BOM付きのUTF8で書く()
    {
        // ShiftJIS の「ﾂｱ」(C2 B1) は、UTF-8 の「±」と同じバイト列
        TextFileFormat.ForNewFile("shift_jis", "LF").CanRepresent("ﾂｱ").Should().BeFalse();
        TextFileFormat.ForNewFile("shift_jis", "LF").CanRepresent("ﾂｱ 日本語").Should().BeTrue();
    }

    [Theory]
    [InlineData("café au lait")]
    [InlineData("café\r\n")]
    [InlineData("résumé")]
    [InlineData("naïve")]
    [InlineData("señor")]
    [InlineData("Größe\r\n")]
    [InlineData("10 €")]
    [InlineData("El límite\r\ndîner\r\n")] // Shift_JIS の「匇」と「絜」としても読めるが、書き戻すと別の符号に変わる
    public void 欧文のANSIのファイルは_ShiftJISと読み違えずに断る(string text)
    {
        File.WriteAllBytes(_folder.File("ansi.txt"), Encoding.GetEncoding(1252).GetBytes(text));

        var read = () => _store.Read("ansi.txt");
        var overwrite = () => _store.Overwrite("ansi.txt", "x");

        read.Should().Throw<TextEncodingException>();
        overwrite.Should().Throw<TextEncodingException>();
        File.ReadAllBytes(_folder.File("ansi.txt")).Should().Equal(Encoding.GetEncoding(1252).GetBytes(text));
    }

    [Theory]
    [InlineData(new byte[] { 0xEF, 0xBB, 0xBF, 0x61, 0xE3, 0x81 })] // UTF-8 の途中で切れている
    [InlineData(new byte[] { 0xFF, 0xFE, 0x61, 0x00, 0x62 })] // UTF-16 の途中で切れている
    [InlineData(new byte[] { 0xFE, 0xFF, 0xD8, 0x00, 0x00, 0x61 })] // サロゲートの片方だけ
    [InlineData(new byte[] { 0x93, 0xFA, 0x96 })] // Shift_JIS の途中で切れている
    public void 壊れたバイト列のファイルは断る(byte[] bytes)
    {
        var decode = () => TextFileFormat.Decode(bytes);

        decode.Should().Throw<TextEncodingException>();
    }

    [Theory]
    [InlineData(new byte[] { 0xFB, 0xFC }, "髙")] // IBM 拡張文字
    [InlineData(new byte[] { 0x81, 0xE6 }, "∵")]
    [InlineData(new byte[] { 0x87, 0x40, 0xB1, 0x81, 0x45 }, "①ｱ・")]
    public void ShiftJISの機種依存文字と半角カナを読める(byte[] bytes, string expected)
    {
        var (text, format) = TextFileFormat.Decode(bytes);

        text.Should().Be(expected);
        format.Encoding.CodePage.Should().Be(932);
    }

    [Theory]
    [InlineData(new byte[] { 0xEE, 0xE0 })] // 「髙」の NEC 選定 IBM 拡張文字の符号。書くと FB FC になる
    [InlineData(new byte[] { 0x87, 0x9A })] // 「∵」の NEC 特殊文字の符号。書くと 81 E6 になる
    [InlineData(new byte[] { 0xFA, 0x4A })] // 「Ⅰ」の IBM 拡張文字の符号。書くと 87 54 になる
    public void 書き戻すと別の符号に変わるShiftJISの文字があれば断る(byte[] bytes)
    {
        var decode = () => TextFileFormat.Decode([0x93, 0xFA, .. bytes]);

        decode.Should().Throw<TextEncodingException>();
    }

    [Fact]
    public void UTF8でないファイルを読むのは_書き戻すと元のバイト列に戻るときだけ()
    {
        var changed = new List<string>();
        for (var lead = 0x80; lead <= 0xFF; lead++)
        {
            for (var trail = 0x20; trail <= 0xFF; trail++)
            {
                byte[] bytes = [(byte)lead, (byte)trail];
                try
                {
                    var (text, format) = TextFileFormat.Decode(bytes);
                    if (!format.Encode(text).SequenceEqual(bytes))
                    {
                        changed.Add(Convert.ToHexString(bytes));
                    }
                }
                catch (TextEncodingException)
                {
                    // 同期しないので、書き戻さない
                }
            }
        }

        changed.Should().BeEmpty();
    }

    [Fact]
    public void 長いバイト列でも_読めたものは書き戻すと元に戻る()
    {
        var random = new Random(20261231);
        var readable = 0;
        for (var i = 0; i < 200_000; i++)
        {
            // 半角の文字と、Shift_JIS の 1 バイト目・2 バイト目になりやすい値を混ぜる
            var bytes = new byte[random.Next(3, 9)];
            for (var j = 0; j < bytes.Length; j++)
            {
                bytes[j] = (byte)(random.Next(4) == 0 ? random.Next(0x20, 0x7F) : random.Next(0x80, 0x100));
            }
            try
            {
                var (text, format) = TextFileFormat.Decode(bytes);
                readable++;
                format.Encode(text).Should().Equal(bytes);
            }
            catch (TextEncodingException)
            {
                // 同期しないので、書き戻さない
            }
        }

        readable.Should().BeGreaterThan(1000);
    }

    [Theory]
    [InlineData(0x80)]
    [InlineData(0xA0)]
    [InlineData(0xFD)]
    [InlineData(0xFE)]
    [InlineData(0xFF)]
    public void ShiftJISに無い1バイトの符号があれば断る(int code)
    {
        var decode = () => TextFileFormat.Decode([0x93, 0xFA, (byte)code, 0x61]);

        decode.Should().Throw<TextEncodingException>();
    }

    [Fact]
    public void ShiftJISで書ける文字は_外字を除いてすべて読める()
    {
        var readable = 0;
        var unreadable = new List<string>();
        for (var c = '\u00A1'; c < '\uFFFF'; c++)
        {
            var bytes = TextFileFormat.ShiftJis.GetBytes([c]);
            if (c is >= '\uE000' and <= '\uF8FF' || TextFileFormat.ShiftJis.GetString(bytes) != c.ToString())
            {
                continue; // 外字か、Shift_JIS で書けない文字
            }
            try
            {
                TextFileFormat.Decode(bytes).Text.Should().Be(c.ToString());
                readable++;
            }
            catch (TextEncodingException)
            {
                unreadable.Add($"U+{(int)c:X4}");
            }
        }

        unreadable.Should().BeEmpty();
        readable.Should().BeGreaterThan(7000);
    }

    [Fact]
    public void ShiftJISと読み違えた欧文のファイルに書き足しても_元の部分は壊れない()
    {
        // 「’s」は Shift_JIS の「痴」と同じバイト列なので、見分けられない
        var original = Encoding.GetEncoding(1252).GetBytes("It’s fine\r\n");
        File.WriteAllBytes(_folder.File("ansi.txt"), original);

        _store.Overwrite("ansi.txt", _store.Read("ansi.txt")!.Text + "\nadded");

        File.ReadAllBytes(_folder.File("ansi.txt")).Should().Equal([.. original, .. "added\r\n"u8]);
    }

    [Fact]
    public void ShiftJISと読み違えた欧文のファイルは_ShiftJISに無い文字を足すと_読み違えたままUTF8に変わる()
    {
        // 見分けられないことの限界 (使い方ガイドに書いた)。前の内容は履歴に残る
        var original = Encoding.GetEncoding(1252).GetBytes("It’s fine\r\n");
        File.WriteAllBytes(_folder.File("ansi.txt"), original);

        _store.Overwrite("ansi.txt", _store.Read("ansi.txt")!.Text + "\n😄");

        File.ReadAllText(_folder.File("ansi.txt")).Should().Be("It痴 fine\r\n😄\r\n");
        var history = Directory.GetFiles(_folder.File(".notebridge"), "*", SearchOption.AllDirectories);
        history.Should().ContainSingle(p => File.ReadAllBytes(p).SequenceEqual(original));
    }

    [Fact]
    public void 新しいファイルは設定の形で作り_同名があれば番号を付ける()
    {
        File.WriteAllText(_folder.File("メモ.txt"), "x");

        var name = _store.CreateNew("メモ", ".txt", "1行目\n2行目");

        name.Should().Be("メモ (2).txt");
        File.ReadAllBytes(_folder.File(name)).Should().Equal(Encoding.UTF8.GetBytes("1行目\r\n2行目\r\n"));
    }

    [Fact]
    public void 書き換える前の内容を履歴に残し_世代数を超えた分を片付ける()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.FromHours(9)));
        var store = new LocalFolderStore(_folder.Path, [".txt"], TextFileFormat.ForNewFile("utf-8", "CRLF"), 2, time,
            path => { _retired.Add(path); File.Delete(path); });
        File.WriteAllText(_folder.File("a.txt"), "版1");

        foreach (var version in new[] { "版2", "版3", "版4" })
        {
            time.Advance(TimeSpan.FromSeconds(1));
            store.Overwrite("a.txt", version);
        }

        var history = Directory.GetFiles(Path.Combine(_folder.Path, ".notebridge", "history")).Select(File.ReadAllText).Order().ToList();
        // 元のファイルが改行で終わっていないので、書き換えた版も改行で終わらない
        history.Should().Equal("版2", "版3");
        _retired.Should().ContainSingle();
        new DirectoryInfo(_folder.File(".notebridge")).Attributes.Should().HaveFlag(FileAttributes.Hidden);
    }

    /// <summary>a.txt を上書きする処理を作る。世代数が 2 で、上書きのたびに 1 秒進める</summary>
    private Action<string> CreateOverwrite()
    {
        var overwrite = CreateOverwriteOf();
        return text => overwrite("a.txt", text);
    }

    private Action<string, string> CreateOverwriteOf()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.FromHours(9)));
        var store = new LocalFolderStore(_folder.Path, [".txt"], TextFileFormat.ForNewFile("utf-8", "CRLF"), 2, time,
            path => { _retired.Add(File.ReadAllText(path)); File.Delete(path); });
        return (name, text) =>
        {
            time.Advance(TimeSpan.FromSeconds(1));
            store.Overwrite(name, text);
        };
    }

    /// <summary>履歴のファイルを、古い順に返す</summary>
    private string[] HistoryFiles() => Directory.GetFiles(Path.Combine(_folder.Path, ".notebridge", "history")).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public void 置き換えられないファイルへの上書きをやり直しても_履歴は1つだけ足して_前の世代を残す()
    {
        var overwrite = CreateOverwrite();
        File.WriteAllText(_folder.File("a.txt"), "版1");
        overwrite("版2");

        // ほかのアプリが、読むのは許すが、置き換えは許さない形で開いている
        using (new FileStream(_folder.File("a.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            for (var i = 0; i < 5; i++)
            {
                FluentActions.Invoking(() => overwrite("版3")).Should().Throw<IOException>();
            }
        }
        HistoryFiles().Select(File.ReadAllText).Should().Equal("版1", "版2");

        overwrite("版3");

        File.ReadAllText(_folder.File("a.txt")).Should().Be("版3");
        HistoryFiles().Select(File.ReadAllText).Should().Equal("版1", "版2");
        _retired.Should().BeEmpty();
    }

    [Fact]
    public void 前に残した内容に戻っていても_最新の履歴と違えば足す()
    {
        var overwrite = CreateOverwrite();
        File.WriteAllText(_folder.File("a.txt"), "版1");
        foreach (var version in new[] { "版2", "版1", "版3" })
        {
            overwrite(version);
        }

        HistoryFiles().Select(File.ReadAllText).Should().Equal("版2", "版1");
        _retired.Should().Equal("版1");
    }

    [Theory]
    [InlineData("memo.txt", "Memo.txt")]
    [InlineData("Memo.txt", "memo.txt")]
    public void 大文字と小文字だけが違う名前で作り直したファイルの履歴も_新しいものを残す(string before, string after)
    {
        var overwrite = CreateOverwriteOf();
        File.WriteAllText(_folder.File(before), "前1");
        overwrite(before, "前2");
        overwrite(before, "前3");
        File.Delete(_folder.File(before));
        File.WriteAllText(_folder.File(after), "版1");

        overwrite(after, "版2");
        overwrite(after, "版3");

        HistoryFiles().Select(File.ReadAllText).Should().BeEquivalentTo("版1", "版2");
        _retired.Should().Equal("前1", "前2");
    }

    [Fact]
    public void 最新の履歴が使用中で読めなくても_履歴を足して上書きする()
    {
        var overwrite = CreateOverwrite();
        File.WriteAllText(_folder.File("a.txt"), "版1");
        overwrite("版2");

        using (new FileStream(HistoryFiles().Single(), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            overwrite("版3");
        }

        File.ReadAllText(_folder.File("a.txt")).Should().Be("版3");
        HistoryFiles().Select(File.ReadAllText).Should().Equal("版1", "版2");
    }

    [Fact]
    public void 削除するときはnotebridgeのtrashへ移す()
    {
        File.WriteAllText(_folder.File("a.txt"), "内容");

        var moved = _store.MoveToTrash("a.txt");

        File.Exists(_folder.File("a.txt")).Should().BeFalse();
        File.ReadAllText(moved).Should().Be("内容");
        moved.Should().StartWith(Path.Combine(_folder.Path, ".notebridge", "trash"));
    }

    [Fact]
    public void フォルダーが見えないときは_trashへ移さず_空のフォルダーも作らない()
    {
        var root = _folder.File("外した");
        var store = new LocalFolderStore(root, [".txt"], TextFileFormat.ForNewFile("utf-8", "CRLF"), historyGenerations: 2);

        var move = () => store.MoveToTrash("a.txt");

        move.Should().Throw<DirectoryNotFoundException>().WithMessage($"*{root}*");
        Directory.Exists(root).Should().BeFalse();
    }

    [Fact]
    public void 空のフォルダーは_見えるものとして扱う()
    {
        _store.RootExists.Should().BeTrue();
        _store.Invoking(s => s.EnsureRootExists()).Should().NotThrow();
        _store.ListFiles().Should().BeEmpty();
    }

    [Fact]
    public void 行き先の無いジャンクションは_見えないものとして扱う()
    {
        var (link, target) = (_folder.File("Notes"), _folder.File("行き先"));
        Directory.CreateDirectory(target);
        TempFolder.CreateJunction(link, target);
        Directory.Delete(target);
        var store = new LocalFolderStore(link, [".txt"], TextFileFormat.ForNewFile("utf-8", "CRLF"), historyGenerations: 2);

        Directory.Exists(link).Should().BeTrue("ジャンクションは残っている");
        store.RootExists.Should().BeFalse();
        store.Invoking(s => s.EnsureRootExists()).Should().Throw<DirectoryNotFoundException>().WithMessage($"*{link}*");
        store.Invoking(s => s.ListFiles()).Should().Throw<DirectoryNotFoundException>().WithMessage($"*{link}*");

        Directory.CreateDirectory(target);
        store.RootExists.Should().BeTrue();
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void 中身を見る権限の無いフォルダーは_見つからないとはせず_権限が無いことを伝える()
    {
        var folder = new DirectoryInfo(_folder.Path);
        var deny = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        var security = folder.GetAccessControl();
        security.AddAccessRule(deny);
        folder.SetAccessControl(security);
        try
        {
            _store.RootExists.Should().BeFalse();
            _store.Invoking(s => s.EnsureRootExists()).Should().Throw<UnauthorizedAccessException>();
        }
        finally
        {
            security.RemoveAccessRule(deny);
            folder.SetAccessControl(security);
        }
        _store.RootExists.Should().BeTrue();
    }

    [Fact]
    public void 書く前と移す前に_書く内容のハッシュを知らせる()
    {
        // 知らせるときのファイルの内容も残す (書いたあとに知らせると、その間に来た監視のイベントを、利用者の保存とみなしてしまう)
        var writes = new List<(string Path, string? Hash, string? Before)>();
        _store.Writing += (path, hash) => writes.Add((path, hash, _store.Read(path)?.Text));

        var name = _store.CreateNew("a", ".txt", "版1");
        _store.Overwrite(name, "版2");
        _store.MoveToTrash(name);

        writes.Should().HaveCount(3);
        writes[0].Should().Be((name, TextNormalizer.Hash("版1"), null));
        writes[1].Should().Match<(string Path, string? Hash, string? Before)>(w => w.Path == name && w.Hash == TextNormalizer.Hash("版2") && w.Before!.StartsWith("版1"));
        writes[2].Should().Match<(string Path, string? Hash, string? Before)>(w => w.Path == name && w.Hash == null && w.Before!.StartsWith("版2"));
    }

    [Fact]
    public void 読み取り専用のファイルも書き換えられ_属性は残る()
    {
        File.WriteAllText(_folder.File("a.txt"), "内容");
        _store.SetReadOnly("a.txt", true);

        _store.Overwrite("a.txt", "新しい内容");

        _store.Read("a.txt")!.Should().Match<LocalFile>(f => f.Text == "新しい内容" && f.IsReadOnly);
    }

    [Fact]
    public void サブフォルダーのパスは受け付けない()
    {
        FluentActions.Invoking(() => _store.Read(@"sub\a.txt")).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => _store.Read(@"..\a.txt")).Should().Throw<ArgumentException>();
    }
}

/// <summary>テスト用の時計。タイマーは、時計を進めたときに、進めたスレッドで動く</summary>
internal sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
{
    private readonly Lock _gate = new();
    private readonly List<ManualTimer> _timers = [];
    private DateTimeOffset _now = now;
    private TimeSpan _elapsed;
    private int _timerStarts;

    /// <summary>タイマーを作った回数と、時間を測り直した回数の合計</summary>
    public int TimerStarts => Volatile.Read(ref _timerStarts);

    public override DateTimeOffset GetUtcNow() => _now.ToUniversalTime();

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => _elapsed.Ticks;

    /// <summary>時計だけを合わせ直す (時間は進まない)</summary>
    public void AdjustClock(TimeSpan by) => _now += by;

    public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("JST", TimeSpan.FromHours(9), "JST", "JST");

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, () => callback(state));
        timer.Change(dueTime, period);
        return timer;
    }

    public void Advance(TimeSpan by)
    {
        List<ManualTimer> due;
        lock (_gate)
        {
            _now += by;
            _elapsed += by;
            due = _timers.Where(t => t.Due <= _now).ToList();
            _timers.RemoveAll(due.Contains);
        }
        due.ForEach(t => t.Callback());
    }

    /// <summary>1 回だけ動くタイマー</summary>
    private sealed class ManualTimer(ManualTimeProvider time, Action callback) : ITimer
    {
        public Action Callback { get; } = callback;

        public DateTimeOffset Due { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            period.Should().Be(Timeout.InfiniteTimeSpan, "くり返すタイマーには対応していない");
            lock (time._gate)
            {
                Due = time._now + dueTime;
                if (!time._timers.Contains(this))
                {
                    time._timers.Add(this);
                }
                time._timerStarts++;
            }
            return true;
        }

        public void Dispose()
        {
            lock (time._gate)
            {
                time._timers.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
