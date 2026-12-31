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
              "imap": { "UserName": "someone@example.com", },
              "folders": [ { "LocalFolder": "C:\\Notes", "ImapFolder": "Notes/NoteBridgeTest" } ],
              "PollIntervalSeconds": 30,
            }
            """);

        var settings = SettingsStore.Load(path);

        settings.Imap.UserName.Should().Be("someone@example.com");
        settings.Folders.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new SyncFolderSettings { LocalFolder = @"C:\Notes", ImapFolder = "Notes/NoteBridgeTest", AllFiles = true });
        settings.Imap.Host.Should().Be("imap.gmail.com");
        settings.Imap.Port.Should().Be(993);
        settings.PollIntervalSeconds.Should().Be(30);
        settings.Extensions.Should().Equal(".txt", ".md");
    }

    [Theory]
    [InlineData("utf-8", "utf-8")]
    [InlineData("UTF-8-BOM", "utf-8-bom")]
    [InlineData("Shift-JIS", "shift_jis")]
    [InlineData("windows-1252", "utf-8")]
    [InlineData("", "utf-8")]
    public void 新しいファイルの文字コードは_選べる名前にそろえて読む(string written, string expected)
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, $$"""{ "NewFileEncoding": "{{written}}" }""");

        SettingsStore.Load(path).NewFileEncoding.Should().Be(expected);
    }

    [Fact]
    public void 値がnullの項目は既定値として読む()
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, """
            { "Folders": [ null, { "LocalFolder": null, "ImapFolder": null, "Files": null } ], "Extensions": null, "Imap": { "Host": null, "UserName": null },
              "NewFileEncoding": null, "NewFileNewLine": null, "NewFileExtension": null, "Language": null, "Theme": null }
            """);

        var settings = SettingsStore.Load(path);

        settings.Should().BeEquivalentTo(new NoteBridgeSettings { Folders = [new SyncFolderSettings()] });
        settings.Validate().Should().NotBeEmpty("足りない設定は、例外にせずに知らせる");

        File.WriteAllText(path, """{ "Folders": null, "Imap": null }""");
        SettingsStore.Load(path).Should().BeEquivalentTo(new NoteBridgeSettings());

        // 配列の中の null は除く
        File.WriteAllText(path, """{ "Extensions": [ null, ".txt" ], "Folders": [ { "LocalFolder": "C:\\無い", "Files": [ null, "a.txt" ] } ] }""");
        var arrays = SettingsStore.Load(path);
        arrays.Extensions.Should().Equal(".txt");
        arrays.Folders.Single().Files.Should().Equal("a.txt");
        arrays.Validate().Should().NotBeEmpty();
    }

    [Fact]
    public void 壊れた設定ファイルは_別の名前で残してから書ける()
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, "{ こわれている");
        var load = () => SettingsStore.Load(path);
        load.Should().Throw<System.Text.Json.JsonException>();

        var kept = SettingsStore.KeepBroken(path);
        SettingsStore.Save(path, new NoteBridgeSettings());

        Path.GetFileName(kept).Should().MatchRegex(@"^settings\.broken-\d{8}-\d{6}\.json$");
        File.ReadAllText(kept!).Should().Be("{ こわれている");
        SettingsStore.Load(path).Should().BeEquivalentTo(new NoteBridgeSettings());
        SettingsStore.KeepBroken(Path.Combine(_folder, "無い.json")).Should().BeNull();
    }

    [Fact]
    public void 書いた設定を読み直すと同じになり_日本語はそのまま書く()
    {
        var path = Path.Combine(_folder, "sub", "settings.json");
        var settings = new NoteBridgeSettings
        {
            Folders =
            [
                new SyncFolderSettings { LocalFolder = @"C:\Users\someone\Documents\メモ", ImapFolder = "Notes/仕事" },
                new SyncFolderSettings { LocalFolder = @"D:\Projects\A", ImapFolder = "Notes/A", AllFiles = false, Files = ["TODO.txt"] },
            ],
            Extensions = [".txt"],
            Imap = { UserName = "xxxx@gmail.com" },
            PollIntervalSeconds = 120,
            StartWithWindows = true,
        };

        SettingsStore.Save(path, settings);
        var reread = SettingsStore.Load(path);

        reread.Should().BeEquivalentTo(settings);
        var json = File.ReadAllText(path);
        json.Should().Contain("Notes/仕事");
        json.Should().NotContain("\"LocalFolder\": null", "前の形式の項目は書かない").And.NotContain("\"Folder\"");
        File.Exists(path + ".tmp").Should().BeFalse();
    }

    [Fact]
    public void 前の形式の設定は_Foldersの1組目にして読む()
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, """
            {
              "LocalFolder": "C:\\Users\\someone\\Documents\\Notes",
              "Imap": { "UserName": "xxxx@gmail.com", "Folder": "Notes/Windows" }
            }
            """);

        var settings = SettingsStore.Load(path);

        settings.Folders.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new SyncFolderSettings { LocalFolder = @"C:\Users\someone\Documents\Notes", ImapFolder = "Notes/Windows" });
        settings.LocalFolder.Should().BeNull();
        settings.Imap.Folder.Should().BeNull();
    }
}
