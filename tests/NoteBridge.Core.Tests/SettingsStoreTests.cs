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

    [Fact]
    public void 書いた設定を読み直すと同じになり_日本語はそのまま書く()
    {
        var path = Path.Combine(_folder, "sub", "settings.json");
        var settings = new NoteBridgeSettings
        {
            LocalFolder = @"C:\Users\someone\Documents\メモ",
            Extensions = [".txt"],
            Imap = { UserName = "xxxx@gmail.com", Folder = "Notes/仕事" },
            PollIntervalSeconds = 120,
            StartWithWindows = true,
        };

        SettingsStore.Save(path, settings);
        var reread = SettingsStore.Load(path);

        reread.Should().BeEquivalentTo(settings);
        File.ReadAllText(path).Should().Contain("Notes/仕事");
        File.Exists(path + ".tmp").Should().BeFalse();
    }
}
