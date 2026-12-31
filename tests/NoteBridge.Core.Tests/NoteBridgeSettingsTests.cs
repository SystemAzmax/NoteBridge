using NoteBridge.Core;

namespace NoteBridge.Core.Tests;

public sealed class NoteBridgeSettingsTests : IDisposable
{
    private readonly TempFolder _root = new();

    public void Dispose() => _root.Dispose();

    /// <summary>テスト用のローカルのフォルダー (作っておく)</summary>
    private string Folder(string name)
    {
        var path = Path.Combine(_root.Path, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private NoteBridgeSettings Valid(params SyncFolderSettings[] folders) => new()
    {
        Folders = folders.Length > 0 ? [.. folders] : [new SyncFolderSettings { LocalFolder = Folder("Notes"), ImapFolder = "Notes/Windows" }],
        Imap = { UserName = "xxxx@gmail.com" },
    };

    [Fact]
    public void 既定値が開発指示書の8章と一致する()
    {
        var settings = new NoteBridgeSettings();

        settings.Folders.Should().BeEmpty();
        settings.Extensions.Should().Equal(".txt", ".md");
        settings.Imap.Host.Should().Be("imap.gmail.com");
        settings.Imap.Port.Should().Be(993);
        settings.PollIntervalSeconds.Should().Be(60);
        settings.DebounceMilliseconds.Should().Be(2000);
        settings.UseImapIdle.Should().BeTrue();
        settings.PropagateLocalDeletes.Should().BeFalse();
        settings.NewFileEncoding.Should().Be("utf-8");
        settings.NewFileNewLine.Should().Be("CRLF");
        settings.NewFileExtension.Should().Be(".txt");
        settings.HistoryGenerations.Should().Be(10);
        settings.StartWithWindows.Should().BeFalse();
        settings.DryRun.Should().BeFalse();

        var folder = new SyncFolderSettings();
        folder.AllFiles.Should().BeTrue();
        folder.Files.Should().BeEmpty();
        folder.SelectedFiles.Should().BeNull("すべて同期する");
    }

    [Fact]
    public void 足りない設定と_新しいファイルの拡張子が対象外であることを知らせる()
    {
        var settings = new NoteBridgeSettings { Extensions = [".md"], Imap = { UserName = "" } };

        settings.Validate().Should().HaveCount(3)
            .And.Contain(e => e.StartsWith("Folders"))
            .And.Contain(e => e.StartsWith("NewFileExtension"))
            .And.Contain(e => e.StartsWith("Imap.UserName"));
    }

    [Fact]
    public void そろった設定は問題なし()
    {
        var settings = Valid(
            new SyncFolderSettings { LocalFolder = Folder("a"), ImapFolder = "Notes/A" },
            new SyncFolderSettings { LocalFolder = Folder("b"), ImapFolder = "Notes/B", AllFiles = false, Files = ["メモ.txt", "todo.MD"] });
        settings.Extensions = ["md", "TXT"];

        settings.Validate().Should().BeEmpty();
    }

    [Fact]
    public void 組の問題は_何組目かを付けて知らせる()
    {
        var settings = Valid(
            new SyncFolderSettings { LocalFolder = Folder("a"), ImapFolder = "Notes/A" },
            new SyncFolderSettings { LocalFolder = "", ImapFolder = "" },
            new SyncFolderSettings { LocalFolder = Path.Combine(_root.Path, "no-such-folder"), ImapFolder = "Notes/C" });

        settings.Validate().Should().BeEquivalentTo(
            "同期するフォルダー 2: LocalFolder (ローカルのフォルダー) が設定されていません。",
            "同期するフォルダー 2: ImapFolder (メモのフォルダー) が設定されていません。",
            $"同期するフォルダー 3: LocalFolder のフォルダーがありません: {Path.Combine(_root.Path, "no-such-folder")}");
        settings.Validate(requireLocalFolders: false).Should().BeEquivalentTo(
            ["同期するフォルダー 2: LocalFolder (ローカルのフォルダー) が設定されていません。", "同期するフォルダー 2: ImapFolder (メモのフォルダー) が設定されていません。"],
            "同期を始めるときは、見つからないフォルダーをその組だけのエラーにする");
    }

    [Fact]
    public void 組は5組まで()
    {
        var folders = Enumerable.Range(1, 6).Select(i => new SyncFolderSettings { LocalFolder = Folder($"f{i}"), ImapFolder = $"Notes/F{i}" }).ToArray();

        Valid(folders[..5]).Validate().Should().BeEmpty();
        Valid(folders).Validate().Should().ContainSingle().Which.Should().StartWith("Folders").And.Contain("5");
    }

    [Fact]
    public void ほかの組と同じフォルダーは使えない_入れ子のフォルダーは使える()
    {
        var parent = Folder("Notes");
        var child = Folder(Path.Combine("Notes", "仕事"));
        var settings = Valid(
            new SyncFolderSettings { LocalFolder = parent, ImapFolder = "Notes/Windows" },
            new SyncFolderSettings { LocalFolder = child, ImapFolder = "Notes/仕事" },
            new SyncFolderSettings { LocalFolder = parent.ToUpperInvariant() + "\\", ImapFolder = "notes/windows" });

        settings.Validate().Should().BeEquivalentTo(
            $"同期するフォルダー 3: LocalFolder ({parent.ToUpperInvariant()}\\) は、同期するフォルダー 1 と同じフォルダーです。",
            "同期するフォルダー 3: ImapFolder (notes/windows) は、同期するフォルダー 1 と同じフォルダーです。");
    }

    [Theory]
    [InlineData("INBOX")]
    [InlineData("[Gmail]/すべてのメール")]
    public void メモの同期に使えないIMAPフォルダーを知らせる(string folder)
    {
        var settings = Valid(new SyncFolderSettings { LocalFolder = Folder("Notes"), ImapFolder = folder });

        settings.Validate().Should().ContainSingle().Which.Should().StartWith("同期するフォルダー 1: ImapFolder");
    }

    [Fact]
    public void 選んだファイルだけ同期するときは_ファイルを選び_フォルダーの中の対象の拡張子のファイル名にする()
    {
        var none = Valid(new SyncFolderSettings { LocalFolder = Folder("a"), ImapFolder = "Notes/A", AllFiles = false });
        var invalid = Valid(new SyncFolderSettings
        {
            LocalFolder = Folder("b"), ImapFolder = "Notes/B", AllFiles = false, Files = ["ok.txt", @"sub\a.txt", "画像.png"],
        });
        var allFiles = Valid(new SyncFolderSettings { LocalFolder = Folder("c"), ImapFolder = "Notes/C", AllFiles = true, Files = ["画像.png"] });

        none.Validate().Should().ContainSingle().Which.Should().Contain("Files");
        invalid.Validate().Should().HaveCount(2).And.Contain(e => e.Contains(@"sub\a.txt")).And.Contain(e => e.Contains("画像.png"));
        allFiles.Validate().Should().BeEmpty("すべて同期するときは、選んだファイルを確かめない");
    }

    [Theory]
    [InlineData("no-such-encoding", "CRLF")]
    [InlineData("windows-1252", "CRLF")] // 作ったファイルを、次の同期で正しく読めない
    [InlineData("utf-16", "CRLF")]
    [InlineData("euc-jp", "CRLF")]
    [InlineData("utf-8", "CR")]
    public void 使えない文字コードと改行を知らせる(string encoding, string newLine)
    {
        var settings = Valid();
        settings.NewFileEncoding = encoding;
        settings.NewFileNewLine = newLine;

        settings.Validate().Should().ContainSingle().Which.Should().StartWith("NewFileEncoding");
    }

    [Fact]
    public void 定期同期の間隔は15秒を下回らず_1日を超えない()
    {
        new NoteBridgeSettings { PollIntervalSeconds = 5 }.PollInterval.Should().Be(TimeSpan.FromSeconds(15));
        new NoteBridgeSettings { PollIntervalSeconds = 90 }.PollInterval.Should().Be(TimeSpan.FromSeconds(90));
        new NoteBridgeSettings { PollIntervalSeconds = int.MaxValue }.PollInterval.Should().Be(TimeSpan.FromDays(1));
    }

    [Fact]
    public void 同期対象の表し方は_大文字小文字と末尾の区切りを区別せず_ファイルの選び方を含まない()
    {
        var settings = new NoteBridgeSettings { Imap = { UserName = "Xxxx@Gmail.com" } };
        var a = new SyncFolderSettings { LocalFolder = @"C:\Notes\", ImapFolder = "Notes/Test" };
        var b = new SyncFolderSettings { LocalFolder = @"c:\notes", ImapFolder = "notes/test", AllFiles = false, Files = ["a.txt"] };
        var c = new SyncFolderSettings { LocalFolder = @"c:\notes", ImapFolder = "Notes/Other" };

        settings.DescribeSyncTarget(a).Should().Be(settings.DescribeSyncTarget(b));
        settings.DescribeSyncTarget(a).Should().NotBe(settings.DescribeSyncTarget(c));
    }

    [Fact]
    public void 同期対象の表し方は_組が1つだった前の形式と同じ()
    {
        // 前の形式の状態 DB に記録した同期対象と比べて、状態 DB を移すため
        var settings = new NoteBridgeSettings { Imap = { UserName = "xxxx@gmail.com" } };

        settings.DescribeSyncTarget(new SyncFolderSettings { LocalFolder = @"C:\Notes", ImapFolder = "Notes/Windows" })
            .Should().Be(@"c:\notes|xxxx@gmail.com@imap.gmail.com:993/notes/windows");
    }

    [Fact]
    public void 前の形式の1組を_Foldersの1組目に移す()
    {
        var settings = new NoteBridgeSettings { LocalFolder = @"C:\Notes", Imap = { Folder = "Notes/仕事" } };

        settings.MigrateLegacyFolder();

        settings.Folders.Should().ContainSingle().Which.Should().BeEquivalentTo(new SyncFolderSettings { LocalFolder = @"C:\Notes", ImapFolder = "Notes/仕事" });
        settings.LocalFolder.Should().BeNull();
        settings.Imap.Folder.Should().BeNull();
    }

    [Fact]
    public void 前の形式でIMAPフォルダーを書いていなければ_前の既定値にする()
    {
        var settings = new NoteBridgeSettings { LocalFolder = @"C:\Notes" };

        settings.MigrateLegacyFolder();

        settings.Folders.Should().ContainSingle().Which.ImapFolder.Should().Be("Notes/Windows");
    }

    [Fact]
    public void Foldersがあれば_前の形式の項目は捨てる()
    {
        var settings = new NoteBridgeSettings
        {
            Folders = [new SyncFolderSettings { LocalFolder = @"C:\A", ImapFolder = "Notes/A" }],
            LocalFolder = @"C:\Old",
            Imap = { Folder = "Notes/Old" },
        };

        settings.MigrateLegacyFolder();

        settings.Folders.Should().ContainSingle().Which.LocalFolder.Should().Be(@"C:\A");
        settings.LocalFolder.Should().BeNull();
        settings.Imap.Folder.Should().BeNull();
    }
}
