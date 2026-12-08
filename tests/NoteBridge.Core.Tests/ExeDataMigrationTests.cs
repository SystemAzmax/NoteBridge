using FluentAssertions;

namespace NoteBridge.Core.Tests;

public sealed class ExeDataMigrationTests : IDisposable
{
    private readonly TempFolder _root = new();
    private readonly string _exe;
    private readonly string _store;

    public ExeDataMigrationTests()
    {
        _exe = Path.Combine(_root.Path, "NoteBridge");
        _store = Path.Combine(_root.Path, "Packages", "SystemAzmax.NoteBridge_xxxx", "LocalState");
    }

    [Fact]
    public void CopyIfNeeded_CopiesSettingsAndStateDatabases()
    {
        Write(_exe, "settings.json", "{}");
        Write(_exe, "state.db", "legacy");
        Write(_exe, "state.db-wal", "wal");
        Write(_exe, Path.Combine("state", "a15ffeb2e6eac3e6.db"), "a");
        Write(_exe, Path.Combine("state", "0123456789abcdef.db"), "b");
        Write(_exe, Path.Combine("logs", "app-20261209.log"), "log");

        var copied = ExeDataMigration.CopyIfNeeded(_exe, _store);

        copied.Should().Equal(
            "state.db",
            "state.db-wal",
            Path.Combine("state", "0123456789abcdef.db"),
            Path.Combine("state", "a15ffeb2e6eac3e6.db"),
            "settings.json");
        File.ReadAllText(Path.Combine(_store, "state", "a15ffeb2e6eac3e6.db")).Should().Be("a");
        File.ReadAllText(Path.Combine(_store, "settings.json")).Should().Be("{}");
        Directory.Exists(Path.Combine(_store, "logs")).Should().BeFalse();
        // exe 版のファイルは残す
        File.Exists(Path.Combine(_exe, "settings.json")).Should().BeTrue();
    }

    [Fact]
    public void CopyIfNeeded_DoesNothing_WhenStoreVersionHasSettings()
    {
        Write(_exe, "settings.json", "exe");
        Write(_exe, Path.Combine("state", "a.db"), "a");
        Write(_store, "settings.json", "store");

        ExeDataMigration.CopyIfNeeded(_exe, _store).Should().BeEmpty();

        File.ReadAllText(Path.Combine(_store, "settings.json")).Should().Be("store");
        File.Exists(Path.Combine(_store, "state", "a.db")).Should().BeFalse();
    }

    [Fact]
    public void CopyIfNeeded_DoesNothing_WhenExeVersionHasNoSettings()
    {
        Write(_exe, Path.Combine("state", "a.db"), "a");

        ExeDataMigration.CopyIfNeeded(_exe, _store).Should().BeEmpty();

        Directory.Exists(_store).Should().BeFalse();
    }

    [Fact]
    public void CopyIfNeeded_DoesNothing_WhenFoldersAreSame()
    {
        Write(_exe, "settings.json", "{}");

        ExeDataMigration.CopyIfNeeded(_exe, _exe).Should().BeEmpty();
    }

    [Fact]
    public void CopyIfNeeded_KeepsExistingStateDatabase()
    {
        Write(_exe, "settings.json", "{}");
        Write(_exe, Path.Combine("state", "a.db"), "exe");
        Write(_store, Path.Combine("state", "a.db"), "store");

        ExeDataMigration.CopyIfNeeded(_exe, _store).Should().Equal("settings.json");

        File.ReadAllText(Path.Combine(_store, "state", "a.db")).Should().Be("store");
    }

    [Fact]
    public void PackageIdentity_ReturnsNull_WhenNotPackaged()
    {
        // テストはパッケージなしで動く
        NoteBridge.Core.Services.PackageIdentity.GetCurrentFamilyName().Should().BeNull();
        AppPaths.IsPackaged.Should().BeFalse();
        AppPaths.DataFolder.Should().Be(AppPaths.ExeDataFolder);
    }

    private static void Write(string folder, string name, string text)
    {
        var path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    public void Dispose() => _root.Dispose();
}
