#if DEBUG
using FluentAssertions;
using NoteBridge.Core.Notes;
using NoteBridge.Core.Services;

namespace NoteBridge.Core.Tests;

/// <summary>見本モード (ストアのスクリーンショット用。Debug ビルドだけ) のメモの置き場所</summary>
public sealed class SampleNoteStoreTests : IDisposable
{
    private readonly TempFolder _root = new();

    [Fact]
    public void SampleMode_IsDisabledWithoutEnvironmentVariable()
    {
        SampleMode.IsEnabled.Should().BeFalse();
        SampleMode.DataFolder.Should().BeNull();
    }

    [Fact]
    public async Task For_ReadsNotesOfTheFolderFromNotesFile()
    {
        var notesFile = _root.File("notes.json");
        File.WriteAllText(notesFile, """{ "Notes/Windows": ["買い物リスト\r\n牛乳", "週末の予定"], "Notes/Work": ["ToDo"] }""");

        var store = SampleNoteStore.For(notesFile, "notes/windows");
        var notes = await store.ListAsync();

        notes.Should().HaveCount(2);
        var texts = new List<string>();
        foreach (var note in notes)
        {
            texts.Add((await store.GetAsync(note)).Text);
        }
        texts.Should().BeEquivalentTo("買い物リスト\n牛乳", "週末の予定");
        (await SampleNoteStore.For(notesFile, "Notes/Other").ListAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task For_ReturnsTheSameStoreForTheSameFolder()
    {
        var notesFile = _root.File("notes.json");
        File.WriteAllText(notesFile, """{ "Notes/Windows": ["メモ"] }""");

        var store = SampleNoteStore.For(notesFile, "Notes/Windows");
        await store.CreateAsync("新しいメモ");

        // 同期を始め直しても、書いた内容が残る (状態 DB と食い違わない)
        SampleNoteStore.For(notesFile, "Notes/Windows").Should().BeSameAs(store);
        (await store.ListAsync()).Should().HaveCount(2);
    }

    [Fact]
    public async Task Uuids_AreTheSameEveryTime()
    {
        var first = await new SampleNoteStore("Notes/Windows", ["a", "b"]).ListAsync();
        var second = await new SampleNoteStore("Notes/Windows", ["a", "b"]).ListAsync();
        var otherFolder = await new SampleNoteStore("Notes/Work", ["a", "b"]).ListAsync();

        second.Select(n => n.Uuid).Should().BeEquivalentTo(first.Select(n => n.Uuid));
        otherFolder.Select(n => n.Uuid).Should().NotIntersectWith(first.Select(n => n.Uuid));
    }

    [Fact]
    public async Task UpdateAsync_AddsNewVersionAndRejectsStaleOne()
    {
        var store = new SampleNoteStore("Notes/Windows", ["メモ\n古い"]);
        var note = (await store.ListAsync()).Single();

        var updated = await store.UpdateAsync(note, "メモ\n新しい");

        updated.Uid.Should().NotBe(note.Uid);
        (await store.GetAsync(updated)).Text.Should().Be("メモ\n新しい");
        var stale = () => store.UpdateAsync(note, "メモ\nもう一度");
        await stale.Should().ThrowAsync<RemoteNoteChangedException>();
    }

    [Fact]
    public async Task TrashAsync_RemovesTheNote()
    {
        var store = new SampleNoteStore("Notes/Windows", ["メモ"]);
        var note = (await store.ListAsync()).Single();

        await store.TrashAsync(note);

        (await store.ListAsync()).Should().BeEmpty();
    }

    public void Dispose() => _root.Dispose();
}
#endif
