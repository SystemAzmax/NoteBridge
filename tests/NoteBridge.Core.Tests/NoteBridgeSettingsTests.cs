using NoteBridge.Core;

namespace NoteBridge.Core.Tests;

public class NoteBridgeSettingsTests
{
    [Fact]
    public void 既定値が開発指示書の8章と一致する()
    {
        var settings = new NoteBridgeSettings();

        settings.Extensions.Should().Equal(".txt", ".md");
        settings.Imap.Host.Should().Be("imap.gmail.com");
        settings.Imap.Port.Should().Be(993);
        settings.Imap.Folder.Should().Be("Notes/Windows");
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
    }

    [Fact]
    public void 足りない設定と_新しいファイルの拡張子が対象外であることを知らせる()
    {
        var settings = new NoteBridgeSettings { Extensions = [".md"], Imap = { UserName = "" } };

        settings.Validate().Should().HaveCount(3)
            .And.Contain(e => e.StartsWith("LocalFolder"))
            .And.Contain(e => e.StartsWith("NewFileExtension"))
            .And.Contain(e => e.StartsWith("Imap.UserName"));
    }

    [Fact]
    public void そろった設定は問題なし()
    {
        var settings = new NoteBridgeSettings { LocalFolder = Path.GetTempPath(), Extensions = ["md", "TXT"], Imap = { UserName = "xxxx@gmail.com" } };

        settings.Validate().Should().BeEmpty();
    }

    [Theory]
    [InlineData("INBOX")]
    [InlineData("[Gmail]/すべてのメール")]
    public void メモの同期に使えないIMAPフォルダーを知らせる(string folder)
    {
        var settings = new NoteBridgeSettings { LocalFolder = Path.GetTempPath(), Imap = { UserName = "xxxx@gmail.com", Folder = folder } };

        settings.Validate().Should().ContainSingle().Which.Should().StartWith("Imap.Folder");
    }

    [Theory]
    [InlineData("no-such-encoding", "CRLF")]
    [InlineData("utf-8", "CR")]
    public void 使えない文字コードと改行を知らせる(string encoding, string newLine)
    {
        var settings = new NoteBridgeSettings
        {
            LocalFolder = Path.GetTempPath(), Imap = { UserName = "xxxx@gmail.com" }, NewFileEncoding = encoding, NewFileNewLine = newLine,
        };

        settings.Validate().Should().ContainSingle().Which.Should().StartWith("NewFileEncoding");
    }

    [Fact]
    public void 定期同期の間隔は15秒を下回らない()
    {
        new NoteBridgeSettings { PollIntervalSeconds = 5 }.PollInterval.Should().Be(TimeSpan.FromSeconds(15));
        new NoteBridgeSettings { PollIntervalSeconds = 90 }.PollInterval.Should().Be(TimeSpan.FromSeconds(90));
    }

    [Fact]
    public void 同期対象の表し方は_大文字小文字と末尾の区切りを区別しない()
    {
        var a = new NoteBridgeSettings { LocalFolder = @"C:\Notes\", Imap = { UserName = "Xxxx@Gmail.com", Folder = "Notes/Test" } };
        var b = new NoteBridgeSettings { LocalFolder = @"c:\notes", Imap = { UserName = "xxxx@gmail.com", Folder = "notes/test" } };
        var c = new NoteBridgeSettings { LocalFolder = @"c:\notes", Imap = { UserName = "xxxx@gmail.com", Folder = "Notes/Other" } };

        a.DescribeSyncTarget().Should().Be(b.DescribeSyncTarget());
        a.DescribeSyncTarget().Should().NotBe(c.DescribeSyncTarget());
    }
}
