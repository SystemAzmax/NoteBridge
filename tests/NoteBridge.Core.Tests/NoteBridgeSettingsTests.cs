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
        settings.PropagateLocalDeletes.Should().BeFalse();
        settings.NewFileEncoding.Should().Be("utf-8");
        settings.NewFileNewLine.Should().Be("CRLF");
        settings.NewFileExtension.Should().Be(".txt");
        settings.HistoryGenerations.Should().Be(10);
        settings.StartWithWindows.Should().BeFalse();
        settings.DryRun.Should().BeFalse();
    }
}
