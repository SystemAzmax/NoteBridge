using System.Net.Sockets;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
using MailKit;
using Microsoft.Extensions.Logging;
using MimeKit.Utils;
using MimeKit;
using NoteBridge.Core.Resources;

namespace NoteBridge.Core.Notes;

/// <summary>
/// Gmail の IMAP のフォルダーに置いたメモ (開発指示書 5 章)。
/// 読み書きするのはコンストラクターで指定した 1 つのフォルダーだけで、ほかには古い版をゴミ箱 (SPECIAL-USE の \Trash) へ移すことしかしない。
/// メッセージを完全に削除する処理 (EXPUNGE など) は持たない。
/// 接続が切れた・認証できないときは <see cref="NoteStoreConnectionException"/> を投げる。
/// </summary>
public sealed class ImapNoteStore : IMailNoteStore
{
    private static readonly HeaderSet SummaryHeaders = new(
        [NoteMessage.TypeHeader, NoteMessage.UuidHeader, NoteMessage.CreatedDateHeader, "Date"]);

    private readonly Func<CancellationToken, Task<ImapClient>> _getClient;
    private readonly string _folderName;
    private readonly string _fromAddress;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;

    /// <param name="client">接続・認証済みのクライアント</param>
    /// <param name="folderName">同期対象の IMAP フォルダー (例: Notes/NoteBridgeTest)</param>
    /// <param name="fromAddress">アカウントのメールアドレス (新しく作るメモの From)</param>
    public ImapNoteStore(ImapClient client, string folderName, string fromAddress, ILogger logger, TimeProvider? time = null)
        : this(_ => Task.FromResult(client ?? throw new ArgumentNullException(nameof(client))), folderName, fromAddress, logger, time)
    {
    }

    /// <param name="provider">接続が切れていれば接続し直すもの</param>
    public ImapNoteStore(ImapClientProvider provider, string folderName, string fromAddress, ILogger logger, TimeProvider? time = null)
        : this((provider ?? throw new ArgumentNullException(nameof(provider))).GetClientAsync, folderName, fromAddress, logger, time)
    {
    }

    private ImapNoteStore(Func<CancellationToken, Task<ImapClient>> getClient, string folderName, string fromAddress, ILogger logger, TimeProvider? time)
    {
        _getClient = getClient;
        ArgumentException.ThrowIfNullOrWhiteSpace(folderName);
        ArgumentException.ThrowIfNullOrWhiteSpace(fromAddress);
        if (!ImapFolders.IsSyncable(folderName))
        {
            throw new ArgumentException(string.Format(Strings.ImapFolderNotAllowed, folderName), nameof(folderName));
        }
        _folderName = folderName;
        _fromAddress = fromAddress;
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _time = time ?? TimeProvider.System;
    }

    public Task<IReadOnlyList<RemoteNoteInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        RunAsync<IReadOnlyList<RemoteNoteInfo>>(async client =>
        {
            var folder = await OpenAsync(client, FolderAccess.ReadOnly, cancellationToken);
            if (folder.Count == 0)
            {
                return [];
            }

            var request = new FetchRequest(MessageSummaryItems.UniqueId) { Headers = SummaryHeaders };
            var summaries = await folder.FetchAsync(0, -1, request, cancellationToken);
            var notes = new List<RemoteNoteInfo>();
            var versions = summaries
                .Where(s => s.Headers is not null && IsNote(s.Headers))
                .GroupBy(s => NoteMessage.NormalizeUuid(s.Headers![NoteMessage.UuidHeader]!));
            foreach (var group in versions)
            {
                // 最後に追加された版 (UID が大きいもの) を先頭にする。
                // 版が複数並んでいるときにどれが新しい内容かは、Date や UID では決められない (同期エンジンが競合として扱う)
                var ordered = group.OrderByDescending(s => s.UniqueId.Id).ToList();
                var latest = ordered[0];
                notes.Add(new RemoteNoteInfo(
                    group.Key,
                    latest.UniqueId.Id,
                    folder.UidValidity,
                    ordered.Skip(1).Select(s => s.UniqueId.Id).ToList(),
                    ParseDate(latest.Headers![NoteMessage.CreatedDateHeader])));
            }
            return notes;
        }, cancellationToken);

    public Task<NoteContent> GetAsync(RemoteNoteInfo note, CancellationToken cancellationToken = default) =>
        RunAsync(async client =>
        {
            var folder = await OpenAsync(client, FolderAccess.ReadOnly, cancellationToken);
            EnsureSameUidValidity(folder, note);
            // BODY.PEEK[] で取るので既読の状態は変わらない
            using var message = await folder.GetMessageAsync(new UniqueId(note.UidValidity, note.Uid), cancellationToken);
            return NoteMessage.Parse(message);
        }, cancellationToken);

    public Task<RemoteNoteInfo> CreateAsync(string text, CancellationToken cancellationToken = default) =>
        RunAsync(async client =>
        {
            var uuid = Guid.NewGuid().ToString("D").ToUpperInvariant();
            var now = _time.GetLocalNow();
            var folder = await OpenAsync(client, FolderAccess.ReadWrite, cancellationToken);
            var uid = await AppendAsync(folder, uuid, text, now, now, cancellationToken);
            _logger.LogInformation("メモを作りました: {Uuid} (UID {Uid})", uuid, uid);
            return new RemoteNoteInfo(uuid, uid, folder.UidValidity, [], now);
        }, cancellationToken);

    public Task<RemoteNoteInfo> UpdateAsync(RemoteNoteInfo note, string text, CancellationToken cancellationToken = default) =>
        RunAsync(async client =>
        {
            // 新しい版を足してからゴミ箱が無いと分かると、古い版と並んだままになるので、足す前に探す
            var trash = await FindTrashAsync(client, cancellationToken);
            var folder = await OpenAsync(client, FolderAccess.ReadWrite, cancellationToken);
            EnsureSameUidValidity(folder, note);

            // 一覧を取ったあとに iPhone で新しい版が追加されていたら、上書きせずに次の同期に回す。
            // Gmail の SEARCH は届いたばかりのメッセージを拾わないことがあるので、一覧のあとに追加された UID の範囲のヘッダーを直接読む
            var lastKnown = note.AllUids.Max();
            var added = await folder.FetchAsync(
                new UniqueIdRange(new UniqueId(folder.UidValidity, lastKnown + 1), UniqueId.MaxValue),
                new FetchRequest(MessageSummaryItems.UniqueId) { Headers = SummaryHeaders },
                cancellationToken);
            if (added.Any(s => s.UniqueId.Id > lastKnown && s.Headers is not null && IsNote(s.Headers) &&
                               NoteMessage.NormalizeUuid(s.Headers[NoteMessage.UuidHeader]!) == note.Uuid))
            {
                throw new RemoteNoteChangedException(note.Uuid);
            }

            var now = _time.GetLocalNow();
            var uid = await AppendAsync(folder, note.Uuid, text, note.CreatedAt ?? now, now, cancellationToken);
            await MoveToTrashAsync(folder, note.AllUids, trash, cancellationToken);
            _logger.LogInformation("メモを更新しました: {Uuid} (UID {OldUid} → {Uid})", note.Uuid, note.Uid, uid);
            return new RemoteNoteInfo(note.Uuid, uid, folder.UidValidity, [], note.CreatedAt ?? now);
        }, cancellationToken);

    public Task<RemoteNoteInfo> KeepVersionAsync(RemoteNoteInfo note, uint uid, CancellationToken cancellationToken = default) =>
        RunAsync(async client =>
        {
            var others = note.AllUids.Where(u => u != uid).ToList();
            if (others.Count > 0)
            {
                var trash = await FindTrashAsync(client, cancellationToken);
                var folder = await OpenAsync(client, FolderAccess.ReadWrite, cancellationToken);
                EnsureSameUidValidity(folder, note);
                await MoveToTrashAsync(folder, others, trash, cancellationToken);
                _logger.LogInformation("並んでいたメモの版を 1 つにしました: {Uuid} (UID {Uid} を残す)", note.Uuid, uid);
            }
            return note with { Uid = uid, OlderUids = [] };
        }, cancellationToken);

    public Task TrashAsync(RemoteNoteInfo note, CancellationToken cancellationToken = default) =>
        RunAsync(async client =>
        {
            var trash = await FindTrashAsync(client, cancellationToken);
            var folder = await OpenAsync(client, FolderAccess.ReadWrite, cancellationToken);
            EnsureSameUidValidity(folder, note);
            await MoveToTrashAsync(folder, note.AllUids, trash, cancellationToken);
            _logger.LogInformation("メモをゴミ箱へ移しました: {Uuid}", note.Uuid);
            return true;
        }, cancellationToken);

    /// <summary>接続を取り、接続まわりの失敗を <see cref="NoteStoreConnectionException"/> にして投げ直す</summary>
    private async Task<T> RunAsync<T>(Func<ImapClient, Task<T>> action, CancellationToken cancellationToken)
    {
        try
        {
            var client = await _getClient(cancellationToken);
            return await action(client);
        }
        catch (AuthenticationException ex)
        {
            throw new NoteStoreConnectionException(Strings.ImapAuthenticationFailed, ex, isAuthenticationFailure: true);
        }
        catch (TimeoutException ex)
        {
            throw new NoteStoreConnectionException(ex.Message, ex, isAuthenticationFailure: false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or ServiceNotConnectedException
                                       or ServiceNotAuthenticatedException or ImapProtocolException or SslHandshakeException)
        {
            throw new NoteStoreConnectionException(Strings.ImapDisconnected, ex, isAuthenticationFailure: false);
        }
    }

    /// <summary>
    /// フォルダーを毎回選び直す (SELECT / EXAMINE)。開いたままの接続からは、別の接続 (iPhone) が追加したメッセージが
    /// サーバーから知らせが来るまで見えないため (docs/note-format.md 9 章)。選び直しても EXPUNGE は起きない
    /// </summary>
    private async Task<IMailFolder> OpenAsync(ImapClient client, FolderAccess access, CancellationToken cancellationToken)
    {
        var folder = await client.GetFolderAsync(_folderName, cancellationToken);
        await folder.OpenAsync(access, cancellationToken);
        return folder;
    }

    private async Task<uint> AppendAsync(IMailFolder folder, string uuid, string text, DateTimeOffset createdAt, DateTimeOffset modifiedAt, CancellationToken cancellationToken)
    {
        using var message = NoteMessage.Build(uuid, text, createdAt, modifiedAt, _fromAddress);
        var appended = await folder.AppendAsync(new AppendRequest(message, MessageFlags.Seen, modifiedAt), cancellationToken);
        if (appended is { } id)
        {
            return id.Id;
        }

        // UIDPLUS が無いサーバー: Message-Id で探す
        var found = await folder.SearchAsync(SearchQuery.HeaderContains("Message-Id", message.MessageId ?? uuid), cancellationToken);
        return found.Count > 0 ? found.Max().Id : throw new InvalidOperationException(string.Format(Strings.ImapAddedNoteNotFound, uuid));
    }

    /// <summary>
    /// ゴミ箱 (SPECIAL-USE の \Trash) を探す。見つからなければ例外にする (完全削除や EXPUNGE で代わりにしない)。
    /// Gmail の設定で、ゴミ箱を IMAP に表示しないようにできる。接続したときに覚えたゴミ箱 (GetFolder) は、
    /// そのあとで隠されても残るので、一覧を取り直して確かめる。
    /// Gmail は、この一覧の返事には \Trash を付けないことがあり、そのときは MailKit が接続したときに覚えた属性を引き継ぐ。
    /// そのため、接続したときに隠れていたゴミ箱は、表示するように直しても、接続し直すまで見つからないことがある
    /// </summary>
    private static async Task<IMailFolder> FindTrashAsync(ImapClient client, CancellationToken cancellationToken)
    {
        foreach (var ns in client.PersonalNamespaces)
        {
            var folders = await client.GetFoldersAsync(ns, StatusItems.None, subscribedOnly: false, cancellationToken);
            if (folders.FirstOrDefault(f => f.Attributes.HasFlag(FolderAttributes.Trash)) is { } trash)
            {
                return trash;
            }
        }
        throw new InvalidOperationException(Strings.ImapTrashNotFound);
    }

    /// <summary>古い版をゴミ箱へ移す。Gmail ではラベルを外すだけだと「すべてのメール」に残るため (5.3)</summary>
    private static async Task MoveToTrashAsync(IMailFolder folder, IEnumerable<uint> uids, IMailFolder trash, CancellationToken cancellationToken)
    {
        var ids = uids.Select(u => new UniqueId(folder.UidValidity, u)).ToList();
        await folder.MoveToAsync(ids, trash, cancellationToken);
    }

    private static void EnsureSameUidValidity(IMailFolder folder, RemoteNoteInfo note)
    {
        if (folder.UidValidity != note.UidValidity)
        {
            throw new RemoteNoteChangedException(note.Uuid);
        }
    }

    private static bool IsNote(HeaderList headers) =>
        string.Equals(headers[NoteMessage.TypeHeader]?.Trim(), NoteMessage.NoteType, StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrWhiteSpace(headers[NoteMessage.UuidHeader]);

    private static DateTimeOffset? ParseDate(string? value) =>
        value is not null && DateUtils.TryParse(value, out var date) ? date : null;
}
