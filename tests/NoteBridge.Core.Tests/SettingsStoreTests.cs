using NoteBridge.Core;

namespace NoteBridge.Core.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "NoteBridge.Tests", Guid.NewGuid().ToString("N"));

    public SettingsStoreTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void ファイルが無ければ既定値を返す()
    {
        var settings = SettingsStore.Load(Path.Combine(_folder, "settings.json"));

        settings.Imap.Host.Should().Be("imap.gmail.com");
        settings.Imap.UserName.Should().BeEmpty();
    }

    [Fact]
    public void 書いた項目だけを読み_書いていない項目は既定値になる()
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, """
            {
              // コメントと末尾のカンマを許す
              "imap": { "UserName": "someone@example.com", "Folder": "Notes/NoteBridgeTest", },
              "PollIntervalSeconds": 30,
            }
            """);

        var settings = SettingsStore.Load(path);

        settings.Imap.UserName.Should().Be("someone@example.com");
        settings.Imap.Folder.Should().Be("Notes/NoteBridgeTest");
        settings.Imap.Host.Should().Be("imap.gmail.com");
        settings.Imap.Port.Should().Be(993);
        settings.PollIntervalSeconds.Should().Be(30);
        settings.Extensions.Should().Equal(".txt", ".md");
    }
}
