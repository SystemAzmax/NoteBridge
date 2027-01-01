#if DEBUG
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NoteBridge.Core.Conversion;

namespace NoteBridge.Core.Notes;

/// <summary>
/// 見本モード (<see cref="Services.SampleMode"/>) のメモの置き場所。メモはメモリー上にだけ置き、notes.json には書き戻さない。
/// IMAP の動き (版ごとに UID が変わる、古い版はゴミ箱へ移る) をまねる。Debug ビルドだけにある。
/// </summary>
internal sealed class SampleNoteStore : IMailNoteStore
{
    private const uint UidValidity = 1;

    private static readonly Dictionary<string, SampleNoteStore> Stores = new(StringComparer.OrdinalIgnoreCase);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, (uint Uid, string Text)> _notes = new(StringComparer.OrdinalIgnoreCase);
    private uint _nextUid = 1;

    /// <param name="texts">メモの本文。UUID はフォルダーの名前と順番から決める (撮るたびに同じになるように)</param>
    internal SampleNoteStore(string imapFolder, IEnumerable<string> texts)
    {
        var index = 0;
        foreach (var text in texts)
        {
            _notes[UuidFor(imapFolder, index++)] = (_nextUid++, TextNormalizer.Normalize(text));
        }
    }

    /// <summary>notes.json のメモのフォルダーの見本。同じフォルダーには同じものを返す</summary>
    public static SampleNoteStore For(string notesFile, string imapFolder)
    {
        lock (Stores)
        {
            var key = notesFile + "|" + imapFolder;
            if (!Stores.TryGetValue(key, out var store))
            {
                var folders = File.Exists(notesFile)
                    ? JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(notesFile)) ?? []
                    : [];
                var texts = folders.FirstOrDefault(f => string.Equals(f.Key, imapFolder, StringComparison.OrdinalIgnoreCase)).Value ?? [];
                store = new SampleNoteStore(imapFolder, texts);
                Stores[key] = store;
            }
            return store;
        }
    }

    private static string UuidFor(string imapFolder, int index)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes($"{imapFolder}/{index}"));
        return new Guid(hash).ToString("D").ToUpperInvariant();
    }

    public Task<IReadOnlyList<RemoteNoteInfo>> ListAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            IReadOnlyList<RemoteNoteInfo> notes = _notes
                .Select(n => new RemoteNoteInfo(n.Key, n.Value.Uid, UidValidity, [], null))
                .ToList();
            return Task.FromResult(notes);
        }
    }

    public Task<NoteContent> GetAsync(RemoteNoteInfo note, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var (_, text) = _notes[note.Uuid];
            return Task.FromResult(new NoteContent(note.Uuid, text, false, null, null));
        }
    }

    public Task<RemoteNoteInfo> CreateAsync(string text, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var uuid = Guid.NewGuid().ToString("D").ToUpperInvariant();
            return Task.FromResult(Put(uuid, text));
        }
    }

    public Task<RemoteNoteInfo> UpdateAsync(RemoteNoteInfo note, string text, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (!_notes.TryGetValue(note.Uuid, out var current) || current.Uid != note.Uid)
            {
                throw new RemoteNoteChangedException(note.Uuid);
            }
            return Task.FromResult(Put(note.Uuid, text));
        }
    }

    /// <summary>見本では版が並ばないので、することは無い</summary>
    public Task<RemoteNoteInfo> KeepVersionAsync(RemoteNoteInfo note, uint uid, CancellationToken cancellationToken = default) =>
        Task.FromResult(note with { Uid = uid, OlderUids = [] });

    public Task TrashAsync(RemoteNoteInfo note, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _notes.Remove(note.Uuid);
            return Task.CompletedTask;
        }
    }

    /// <summary>新しい版を置く。本物と同じく、メモの HTML にしてから読み戻した本文にする</summary>
    private RemoteNoteInfo Put(string uuid, string text)
    {
        var uid = _nextUid++;
        _notes[uuid] = (uid, NoteHtmlConverter.ToText(NoteHtmlConverter.ToHtml(text)));
        return new RemoteNoteInfo(uuid, uid, UidValidity, [], null);
    }
}
#endif
