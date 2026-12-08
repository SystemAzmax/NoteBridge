using System.Globalization;
using System.Text;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using Microsoft.Extensions.Logging;
using NoteBridge.Core;

namespace NoteBridge.Cli;

/// <summary>
/// フェーズ 0 の dump コマンド。IMAP には一切書き込まない。
/// - フォルダーは EXAMINE (FolderAccess.ReadOnly) で開く
/// - 本文は BODY.PEEK[] で取るので、\Seen フラグも変わらない
/// - フォルダーを閉じるときに CLOSE / EXPUNGE はせず、LOGOUT だけで切断する
/// </summary>
internal sealed class DumpCommand(ILogger logger)
{
    public const string Usage = """
          dump --list-folders [--user <アドレス>]
              IMAP フォルダーの名前と属性 (SPECIAL-USE の \Trash など) を表示する。メッセージは読まない
          dump --folder <IMAP フォルダー> [--trace-versions] [--uuid <UUID>[,<UUID>...]] [--out <フォルダー>] [--user <アドレス>]
              指定したフォルダーを読み取り専用で開き、メッセージを生の MIME のまま <UID>.eml に出力する
              --trace-versions  出力したメモの UUID で「すべてのメール」と「ゴミ箱」を検索し、
                                一致したメッセージ (古い版など) だけを versions/ に出力する
              --uuid            フォルダーに無いメモ (iPhone で削除したメモなど) の UUID も検索する。
                                --trace-versions を付けたのと同じく検索する
              --out             出力先 (既定: %LOCALAPPDATA%\NoteBridge\dump)。
                                その下の <フォルダー名>\<日時>\ に出力する
        """;

    private const string UuidHeader = "X-Universally-Unique-Identifier";

    private static readonly string[] OptionNames = ["--folder", "--out", "--user", "--uuid"];
    private static readonly string[] SwitchNames = ["--list-folders", "--trace-versions"];

    private static readonly MessageSummaryItems SummaryItems =
        MessageSummaryItems.UniqueId | MessageSummaryItems.Flags | MessageSummaryItems.InternalDate |
        MessageSummaryItems.Size | MessageSummaryItems.Headers |
        MessageSummaryItems.GMailMessageId | MessageSummaryItems.GMailThreadId | MessageSummaryItems.GMailLabels;

    public async Task<int> RunAsync(IEnumerable<string> rawArgs, CancellationToken cancellationToken)
    {
        var args = CommandArgs.Parse(rawArgs, OptionNames, SwitchNames);
        var listFolders = args.Has("--list-folders");
        var folderName = args.Get("--folder");
        if (listFolders == (folderName is not null))
        {
            throw new CommandLineException("--list-folders か --folder のどちらか一方を指定してください。");
        }
        var extraUuids = ParseUuids(args.Get("--uuid"));
        if (listFolders && extraUuids.Count > 0)
        {
            throw new CommandLineException("--uuid は --folder と一緒に指定してください。");
        }

        var imap = ImapLogin.ResolveSettings(args);
        using var client = await ImapLogin.ConnectAsync(imap, cancellationToken);
        try
        {
            if (listFolders)
            {
                await ListFoldersAsync(client, cancellationToken);
            }
            else
            {
                var outRoot = args.Get("--out") ?? Path.Combine(AppPaths.DataFolder, "dump");
                await DumpFolderAsync(client, folderName!, outRoot, args.Has("--trace-versions"), extraUuids, cancellationToken);
            }
        }
        finally
        {
            if (client.IsConnected)
            {
                await client.DisconnectAsync(quit: true, CancellationToken.None);
            }
        }
        return 0;
    }

    private async Task ListFoldersAsync(ImapClient client, CancellationToken cancellationToken)
    {
        Console.WriteLine($"SPECIAL-USE: {(client.Capabilities.Contains(ImapCapability.SpecialUse) ? "対応" : "非対応")}");
        foreach (var ns in client.PersonalNamespaces)
        {
            Console.WriteLine($"名前空間: \"{ns.Path}\" 区切り文字: '{ns.DirectorySeparator}'");
            var folders = await client.GetFoldersAsync(ns, StatusItems.None, subscribedOnly: false, cancellationToken);
            foreach (var folder in folders.OrderBy(f => f.FullName, StringComparer.Ordinal))
            {
                Console.WriteLine($"  {folder.FullName}    [{folder.Attributes}]");
            }
            logger.LogInformation("フォルダー一覧を表示しました ({Count} 件)", folders.Count);
        }
    }

    private async Task DumpFolderAsync(ImapClient client, string folderName, string outRoot, bool traceVersions, IReadOnlyList<string> extraUuids, CancellationToken cancellationToken)
    {
        var folder = await client.GetFolderAsync(folderName, cancellationToken);
        await folder.OpenAsync(FolderAccess.ReadOnly, cancellationToken);

        var outDir = Path.Combine(outRoot, ToSafeFileName(folder.FullName), DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(outDir);

        Console.WriteLine($"{folder.FullName} を読み取り専用で開きました (UIDVALIDITY {folder.UidValidity}, {folder.Count} 件)");
        logger.LogInformation("{Folder} を EXAMINE で開きました (UIDVALIDITY {UidValidity}, {Count} 件)", folder.FullName, folder.UidValidity, folder.Count);

        IList<IMessageSummary> summaries = folder.Count == 0
            ? []
            : await folder.FetchAsync(0, -1, new FetchRequest(SummaryItems), cancellationToken);
        await WriteMessagesAsync(folder, summaries, outDir, cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(outDir, "folder.txt"),
            $"Folder\t{folder.FullName}\nUidValidity\t{folder.UidValidity}\nCount\t{folder.Count}\nDumpedAt\t{DateTimeOffset.Now:O}\n",
            cancellationToken);

        if (traceVersions || extraUuids.Count > 0)
        {
            var uuids = summaries
                .Select(s => s.Headers?[UuidHeader])
                .Where(u => !string.IsNullOrWhiteSpace(u))
                .Select(u => u!.Trim())
                .Concat(extraUuids)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            await TraceVersionsAsync(client, uuids, Path.Combine(outDir, "versions"), cancellationToken);
        }

        Console.WriteLine($"出力先: {outDir}");
    }

    /// <summary>メモの UUID で「すべてのメール」と「ゴミ箱」を検索し、一致したメッセージだけを出力する</summary>
    private async Task TraceVersionsAsync(ImapClient client, IReadOnlyList<string> uuids, string outDir, CancellationToken cancellationToken)
    {
        if (uuids.Count == 0)
        {
            Console.WriteLine($"{UuidHeader} のあるメッセージが無いので、版の検索はしません。");
            return;
        }
        if (!client.Capabilities.Contains(ImapCapability.SpecialUse) && !client.Capabilities.Contains(ImapCapability.XList))
        {
            Console.WriteLine("サーバーが SPECIAL-USE に対応していないので、版の検索はしません。");
            return;
        }

        foreach (var (special, label) in new[] { (SpecialFolder.All, "all"), (SpecialFolder.Trash, "trash") })
        {
            var folder = client.GetFolder(special);
            if (folder is null)
            {
                Console.WriteLine($"{special} 属性のフォルダーがありません。");
                continue;
            }

            await folder.OpenAsync(FolderAccess.ReadOnly, cancellationToken);
            Console.WriteLine($"{folder.FullName} ({special}) を読み取り専用で開きました");
            logger.LogInformation("{Folder} を EXAMINE で開きました (版の検索)", folder.FullName);

            var uids = new SortedSet<UniqueId>();
            foreach (var uuid in uuids)
            {
                var found = await folder.SearchAsync(SearchQuery.HeaderContains(UuidHeader, uuid), cancellationToken);
                Console.WriteLine($"  {uuid}: {found.Count} 件");
                uids.UnionWith(found);
            }
            if (uids.Count == 0)
            {
                continue;
            }

            var summaries = await folder.FetchAsync(uids.ToList(), new FetchRequest(SummaryItems), cancellationToken);
            await WriteMessagesAsync(folder, summaries, Path.Combine(outDir, label), cancellationToken);
        }
    }

    /// <summary>メッセージを生の MIME のまま &lt;UID&gt;.eml に書き、一覧を index.tsv に書く</summary>
    private async Task WriteMessagesAsync(IMailFolder folder, IList<IMessageSummary> summaries, string outDir, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(outDir);
        var index = new StringBuilder("UID\tInternalDate\tFlags\tSize\tX-GM-MSGID\tX-GM-THRID\tX-GM-LABELS\tUUID\tSubject\n");

        foreach (var summary in summaries.OrderBy(s => s.UniqueId))
        {
            var uid = summary.UniqueId;
            // section "" は BODY.PEEK[] (メッセージ全体をそのまま、既読にしない)
            await using (var source = await folder.GetStreamAsync(uid, "", cancellationToken))
            await using (var file = File.Create(Path.Combine(outDir, $"{uid.Id}.eml")))
            {
                await source.CopyToAsync(file, cancellationToken);
            }

            var uuid = summary.Headers?[UuidHeader] ?? "";
            var subject = summary.Headers?["Subject"] ?? "";
            var labels = summary.GMailLabels is null ? "" : string.Join(",", summary.GMailLabels);
            index.Append(CultureInfo.InvariantCulture,
                $"{uid.Id}\t{summary.InternalDate:O}\t{summary.Flags}\t{summary.Size}\t{summary.GMailMessageId}\t{summary.GMailThreadId}\t{Tsv(labels)}\t{Tsv(uuid)}\t{Tsv(subject)}\n");

            Console.WriteLine($"  UID {uid.Id}  {uuid}  {subject}");
            logger.LogInformation("{Folder} UID {Uid} を出力しました ({Uuid} {Subject})", folder.FullName, uid.Id, uuid, subject);
        }

        await File.WriteAllTextAsync(Path.Combine(outDir, "index.tsv"), index.ToString(), new UTF8Encoding(false), cancellationToken);
    }

    /// <summary>--uuid の値 (カンマ区切り) を、メモのヘッダーと同じ大文字・ハイフン区切りの形にする</summary>
    private static List<string> ParseUuids(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return [];
        }
        var result = new List<string>();
        foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Guid.TryParse(part, out var guid))
            {
                throw new CommandLineException($"UUID の形ではありません: {part}");
            }
            result.Add(guid.ToString("D").ToUpperInvariant());
        }
        return result;
    }

    private static string Tsv(string value) => value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

    /// <summary>IMAP フォルダー名を、出力先のフォルダー名に使える形にする</summary>
    private static string ToSafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        return new string(chars).Trim().TrimEnd('.');
    }
}
