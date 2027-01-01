using NoteBridge.Core.Conversion;
using NoteBridge.Core.Notes;

namespace NoteBridge.Core.Tests;

/// <summary>
/// テスト用のメモの置き場所。IMAP の動き (版ごとに UID が変わる、古い版はゴミ箱へ移る) をまねる。
/// iPhone での編集・削除は Simulate〜 で再現する。
/// </summary>
internal sealed class InMemoryNoteStore : IMailNoteStore
{
    private readonly Dictionary<string, List<Version>> _notes = new(StringComparer.OrdinalIgnoreCase);
    private uint _nextUid = 1;

    public uint UidValidity { get; private set; } = 1;

    /// <summary>ゴミ箱へ移した版</summary>
    public List<(string Uuid, string Text)> Trash { get; } = [];

    /// <summary>次の UpdateAsync で、別の版が追加されていたことにする</summary>
    public bool ThrowChangedOnNextUpdate { get; set; }

    public int CreateCount { get; private set; }

    public int UpdateCount { get; private set; }

    public int GetCount { get; private set; }

    /// <summary>今の内容 (正規化済み)。無ければ null</summary>
    public string? TextOf(string uuid) => _notes.TryGetValue(uuid, out var versions) ? versions[^1].Text : null;

    public bool IsReadOnly(string uuid) => _notes[uuid][^1].ReadOnly;

    public IReadOnlyCollection<string> Uuids => _notes.Keys;

    /// <summary>iPhone で新しいメモを作ったことにする</summary>
    public string SimulateNewNote(string text, bool readOnly = false)
    {
        var uuid = Guid.NewGuid().ToString("D").ToUpperInvariant();
        _notes[uuid] = [new Version(_nextUid++, TextNormalizer.Normalize(text), readOnly)];
        return uuid;
    }

    /// <summary>
    /// iPhone で編集したことにする (新しい版を追加し、古い版はラベルが外れてフォルダーから消える)。
    /// ほかのスレッドが途中の状態を読まないように、版の一覧ごと入れ替える
    /// </summary>
    public void SimulateEdit(string uuid, string text, bool? readOnly = null) =>
        _notes[uuid] = [new Version(_nextUid++, TextNormalizer.Normalize(text), readOnly ?? _notes[uuid][^1].ReadOnly)];

    /// <summary>iPhone の編集の途中 (新しい版を追加し、古い版がまだフォルダーに残っている)</summary>
    public void SimulateEditInProgress(string uuid, string text, bool? readOnly = null)
    {
        var versions = _notes[uuid];
        versions.Add(new Version(_nextUid++, TextNormalizer.Normalize(text), readOnly ?? versions[^1].ReadOnly));
    }

    /// <summary>iPhone の編集の途中を終える (最後の版だけを残し、ほかの版はラベルが外れてフォルダーから消える)</summary>
    public void SimulateFinishEdit(string uuid)
    {
        var versions = _notes[uuid];
        versions.RemoveRange(0, versions.Count - 1);
    }

    /// <summary>フォルダーに並んでいる版の数</summary>
    public int VersionCount(string uuid) => _notes[uuid].Count;

    /// <summary>iPhone で削除したことにする (フォルダーから無くなる)</summary>
    public void SimulateDelete(string uuid) => _notes.Remove(uuid);

    private readonly Dictionary<string, List<Version>> _hidden = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>一時的にフォルダーから見えなくする (iPhone の編集の途中で、古い版を消して新しい版がまだ無い瞬間)</summary>
    public void Hide(string uuid)
    {
        _hidden[uuid] = _notes[uuid];
        _notes.Remove(uuid);
    }

    public void Unhide(string uuid)
    {
        _notes[uuid] = _hidden[uuid];
        _hidden.Remove(uuid);
    }

    /// <summary>NoteBridge が書いた内容は、メモの HTML にしてから読み戻したものを保存する (実際の往復に合わせる)</summary>
    private static string RoundTrip(string text) => NoteHtmlConverter.ToText(NoteHtmlConverter.ToHtml(text));

    /// <summary>UIDVALIDITY が変わったことにする (UID が振り直される)</summary>
    public void SimulateUidValidityChange()
    {
        UidValidity++;
        foreach (var versions in _notes.Values)
        {
            for (var i = 0; i < versions.Count; i++)
            {
                versions[i] = versions[i] with { Uid = _nextUid++ };
            }
        }
    }

    public Task<IReadOnlyList<RemoteNoteInfo>> ListAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<RemoteNoteInfo> result = _notes
            .Select(kv => new RemoteNoteInfo(kv.Key, kv.Value[^1].Uid, UidValidity,
                kv.Value.Take(kv.Value.Count - 1).Select(v => v.Uid).ToList(), null))
            .ToList();
        return Task.FromResult(result);
    }

    /// <summary>本文を読む直前に呼ぶ (同期の途中でファイルが保存される場面を作るため)</summary>
    public Action? BeforeGet { get; set; }

    public Task<NoteContent> GetAsync(RemoteNoteInfo note, CancellationToken cancellationToken = default)
    {
        GetCount++;
        BeforeGet?.Invoke();
        var version = _notes[note.Uuid].Single(v => v.Uid == note.Uid);
        return Task.FromResult(new NoteContent(note.Uuid, version.Text, version.ReadOnly, null, null));
    }

    /// <summary>メモを作る直前に呼ぶ (作る途中で接続が切れる場面を作るため)</summary>
    public Action? BeforeCreate { get; set; }

    public Task<RemoteNoteInfo> CreateAsync(string text, CancellationToken cancellationToken = default)
    {
        BeforeCreate?.Invoke();
        CreateCount++;
        var uuid = Guid.NewGuid().ToString("D").ToUpperInvariant();
        var version = new Version(_nextUid++, RoundTrip(text), false);
        _notes[uuid] = [version];
        return Task.FromResult(new RemoteNoteInfo(uuid, version.Uid, UidValidity, [], null));
    }

    public Task<RemoteNoteInfo> UpdateAsync(RemoteNoteInfo note, string text, CancellationToken cancellationToken = default)
    {
        if (ThrowChangedOnNextUpdate)
        {
            ThrowChangedOnNextUpdate = false;
            throw new RemoteNoteChangedException(note.Uuid);
        }
        var versions = _notes[note.Uuid];
        if (versions.Any(v => !note.AllUids.Contains(v.Uid)))
        {
            throw new RemoteNoteChangedException(note.Uuid);
        }

        UpdateCount++;
        Trash.AddRange(versions.Select(v => (note.Uuid, v.Text)));
        // ほかのスレッドが途中の状態を読まないように、版の一覧ごと入れ替える
        var version = new Version(_nextUid++, RoundTrip(text), false);
        _notes[note.Uuid] = [version];
        return Task.FromResult(new RemoteNoteInfo(note.Uuid, version.Uid, UidValidity, [], null));
    }

    public Task<RemoteNoteInfo> KeepVersionAsync(RemoteNoteInfo note, uint uid, CancellationToken cancellationToken = default)
    {
        var versions = _notes[note.Uuid];
        bool IsMoved(Version version) => version.Uid != uid && note.AllUids.Contains(version.Uid);
        Trash.AddRange(versions.Where(IsMoved).Select(v => (note.Uuid, v.Text)));
        _notes[note.Uuid] = versions.Where(v => !IsMoved(v)).ToList();
        return Task.FromResult(note with { Uid = uid, OlderUids = [] });
    }

    public Task TrashAsync(RemoteNoteInfo note, CancellationToken cancellationToken = default)
    {
        Trash.AddRange(_notes[note.Uuid].Select(v => (note.Uuid, v.Text)));
        _notes.Remove(note.Uuid);
        return Task.CompletedTask;
    }

    private sealed record Version(uint Uid, string Text, bool ReadOnly);
}
