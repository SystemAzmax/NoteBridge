using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using MailKit.Net.Imap;
using MailKit.Security;

namespace NoteBridge.Core.Tests;

/// <summary>
/// この PC の中だけで動く、偽の IMAP サーバー (本物のサーバーにはつながない)。接続は 1 つずつ受ける (前の接続が切れたら、次を受ける)。
/// メモのフォルダー (Notes) とゴミ箱 (Trash) を持ち、足されたメッセージをそのまま覚えて返す。<see cref="ImapNoteStoreTrashTests"/> が使うコマンドにだけ答える
/// </summary>
internal sealed class FakeNotesImapServer : IAsyncDisposable
{
    private const string Capabilities = "IMAP4rev1 SPECIAL-USE UIDPLUS MOVE";

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new(TimeSpan.FromSeconds(30));
    private readonly Lock _lock = new();
    private readonly List<(uint Uid, byte[] Message)> _notes = [];
    private readonly List<string> _commands = [];
    private readonly Task _serving;
    private bool _trashListed;
    private bool _moveFails;
    private int _trashCount;
    private uint _nextUid = 1;

    /// <param name="trashListed">ゴミ箱を一覧に出すか (Gmail の設定の「IMAP で表示」)</param>
    public FakeNotesImapServer(bool trashListed)
    {
        _trashListed = trashListed;
        _listener.Start();
        _serving = ServeAsync();
    }

    public bool TrashListed
    {
        set { lock (_lock) { _trashListed = value; } }
    }

    /// <summary>ゴミ箱への移動 (UID MOVE) を、何も移さずに失敗にするか</summary>
    public bool MoveFails
    {
        set { lock (_lock) { _moveFails = value; } }
    }

    /// <summary>メモのフォルダーにあるメッセージの数</summary>
    public int NoteCount
    {
        get { lock (_lock) { return _notes.Count; } }
    }

    /// <summary>ゴミ箱へ移されたメッセージの数</summary>
    public int TrashCount
    {
        get { lock (_lock) { return _trashCount; } }
    }

    /// <summary>前に呼んでから受け取った、メッセージを変えるコマンド</summary>
    public string[] TakeChanges()
    {
        lock (_lock)
        {
            var changes = _commands.Where(c => c is "APPEND" or "UID MOVE" or "UID COPY" or "UID STORE" or "UID EXPUNGE" or "EXPUNGE").ToArray();
            _commands.Clear();
            return changes;
        }
    }

    public async Task<ImapClient> ConnectAsync()
    {
        var client = new ImapClient();
        await client.ConnectAsync("127.0.0.1", ((IPEndPoint)_listener.LocalEndpoint).Port, SecureSocketOptions.None, _stop.Token);
        await client.AuthenticateAsync("user@example.com", "password", _stop.Token);
        return client;
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        await _serving;
        _listener.Dispose();
        _stop.Dispose();
    }

    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            await ServeOneAsync();
        }
    }

    private async Task ServeOneAsync()
    {
        try
        {
            using var connection = await _listener.AcceptTcpClientAsync(_stop.Token);
            await using var stream = connection.GetStream();
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"* OK [CAPABILITY {Capabilities}] ready\r\n"), _stop.Token);
            while (await ReadLineAsync(stream) is { } line)
            {
                // APPEND のメッセージは、行の終わりの {長さ} のあとに続く
                byte[] literal = [];
                if (Regex.Match(line, @"\{(\d+)\}$") is { Success: true } size)
                {
                    await stream.WriteAsync("+ OK\r\n"u8.ToArray(), _stop.Token);
                    literal = new byte[int.Parse(size.Groups[1].Value)];
                    await stream.ReadExactlyAsync(literal, _stop.Token);
                    await ReadLineAsync(stream);
                }
                var parts = line.Split(' ', 2);
                await stream.WriteAsync(Respond(parts[0], parts[1], literal), _stop.Token);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException { SocketErrorCode: SocketError.OperationAborted })
        {
            // 切断されたか、終わらせた (接続を待ち始めるのと同時に取り消すと、SocketException になることがある)
        }
    }

    private byte[] Respond(string tag, string command, byte[] literal)
    {
        var output = new MemoryStream();
        void Line(string text) => output.Write(Encoding.ASCII.GetBytes(text + "\r\n"));
        var words = command.ToUpperInvariant().Split(' ');
        var name = words[0] == "UID" ? $"UID {words[1]}" : words[0];
        var code = "";
        lock (_lock)
        {
            _commands.Add(name);
            switch (name)
            {
                case "CAPABILITY":
                    Line($"* CAPABILITY {Capabilities}");
                    break;
                case "LOGIN":
                    code = $"[CAPABILITY {Capabilities}] ";
                    break;
                case "LIST":
                    foreach (var folder in ListFolders(specialUseOnly: words[1] == "(SPECIAL-USE)", pattern: command.Split(' ')[^1].Trim('"')))
                    {
                        Line(folder);
                    }
                    break;
                case "SELECT" or "EXAMINE":
                    Line("* FLAGS (\\Seen \\Deleted)");
                    Line($"* {_notes.Count} EXISTS");
                    Line("* OK [UIDVALIDITY 7] ok");
                    Line($"* OK [UIDNEXT {_nextUid}] ok");
                    code = name == "SELECT" ? "[READ-WRITE] " : "[READ-ONLY] ";
                    break;
                case "FETCH" or "UID FETCH":
                    Fetch(command, byUid: name == "UID FETCH", output);
                    break;
                case "APPEND":
                    _notes.Add((_nextUid, literal));
                    Line($"* {_notes.Count} EXISTS");
                    code = $"[APPENDUID 7 {_nextUid++}] ";
                    break;
                case "UID MOVE" when _moveFails:
                    return Encoding.ASCII.GetBytes($"{tag} NO failed\r\n");
                case "UID MOVE":
                    foreach (var index in Select(words[2], byUid: true).OrderDescending())
                    {
                        _notes.RemoveAt(index);
                        _trashCount++;
                        Line($"* {index + 1} EXPUNGE");
                    }
                    break;
            }
        }
        Line($"{tag} OK {code}done");
        return output.ToArray();
    }

    private IEnumerable<string> ListFolders(bool specialUseOnly, string pattern)
    {
        if (pattern.Length == 0)
        {
            return ["* LIST (\\Noselect) \"/\" \"\""];
        }
        var folders = new List<(string Name, string Attributes)>();
        if (!specialUseOnly)
        {
            folders.AddRange([("INBOX", ""), ("Notes", "")]);
        }
        if (_trashListed)
        {
            // 公開されている記録では、Gmail は、ゴミ箱の属性を SPECIAL-USE を頼んだ一覧にだけ付ける
            folders.Add(("Trash", specialUseOnly ? " \\Trash" : ""));
        }
        return folders.Where(f => pattern is "*" or "%" || f.Name == pattern).Select(f => $"* LIST (\\HasNoChildren{f.Attributes}) \"/\" \"{f.Name}\"");
    }

    private void Fetch(string command, bool byUid, MemoryStream output)
    {
        var request = Regex.Match(command, @"FETCH (\S+) \((.*)\)$");
        var items = request.Groups[2].Value;
        var fields = Regex.Match(items, @"HEADER\.FIELDS \(([^)]*)\)");
        foreach (var index in Select(request.Groups[1].Value, byUid))
        {
            var (uid, message) = _notes[index];
            var (section, body) = fields.Success ? ($"BODY[{fields.Value}]", HeadersOf(message, fields.Groups[1].Value.Split(' '))) : ("BODY[]", message);
            output.Write(Encoding.ASCII.GetBytes($"* {index + 1} FETCH (UID {uid} {section} {{{body.Length}}}\r\n"));
            output.Write(body);
            output.Write(")\r\n"u8);
        }
    }

    /// <summary>番号の範囲 (1:*、2,5 など) に当たるメッセージの位置</summary>
    private int[] Select(string set, bool byUid)
    {
        if (_notes.Count == 0)
        {
            return [];
        }
        uint NumberOf(int index) => byUid ? _notes[index].Uid : (uint)index + 1;
        uint Parse(string number) => number == "*" ? NumberOf(_notes.Count - 1) : uint.Parse(number);
        // 「n:*」は、n が最後の番号より大きくても、最後の 1 件に当たる (IMAP の決まり)
        var ranges = set.Split(',').Select(part => part.Split(':')).Select(ends => (A: Parse(ends[0]), B: Parse(ends[^1])))
            .Select(r => (From: Math.Min(r.A, r.B), To: Math.Max(r.A, r.B))).ToList();
        return Enumerable.Range(0, _notes.Count).Where(i => ranges.Any(r => NumberOf(i) >= r.From && NumberOf(i) <= r.To)).ToArray();
    }

    private static byte[] HeadersOf(byte[] message, string[] names)
    {
        var text = Encoding.Latin1.GetString(message);
        var head = text[..text.IndexOf("\r\n\r\n", StringComparison.Ordinal)];
        // 空白で始まる行は、前のヘッダーの続き
        var headers = Regex.Split(head, @"\r\n(?![ \t])").Where(h => names.Any(n => h.StartsWith(n + ":", StringComparison.OrdinalIgnoreCase)));
        return Encoding.Latin1.GetBytes(string.Concat(headers.Select(h => h + "\r\n")) + "\r\n");
    }

    private async Task<string?> ReadLineAsync(NetworkStream stream)
    {
        var bytes = new List<byte>();
        var one = new byte[1];
        while (await stream.ReadAsync(one, _stop.Token) > 0)
        {
            bytes.Add(one[0]);
            if (bytes is [.., (byte)'\r', (byte)'\n'])
            {
                return Encoding.Latin1.GetString([.. bytes[..^2]]);
            }
        }
        return null;
    }
}
