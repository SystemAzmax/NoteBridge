using System.Runtime.Versioning;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using Microsoft.Extensions.Logging.Abstractions;
using NoteBridge.Core.Credentials;
using NoteBridge.Core.Notes;
using Xunit.Abstractions;

namespace NoteBridge.Core.Tests;

/// <summary>
/// 実際の Gmail の IMAP に接続する手動テスト (フェーズ 1)。環境変数 NOTEBRIDGE_TEST_IMAP=1 のときだけ動く (<see cref="ImapFactAttribute"/>)。
/// 書き込むのはテスト専用フォルダー Notes/NoteBridgeTest だけ。
/// アドレスは環境変数 NOTEBRIDGE_TEST_USER か settings.json の Imap.UserName、
/// アプリパスワードは資格情報マネージャー (notebridge credential set で保存したもの) から読む。
/// </summary>
[Trait("Category", "Imap")]
[SupportedOSPlatform("windows")]
public sealed class ImapNoteStoreTests(ITestOutputHelper output)
{
    private const string TestFolder = "Notes/NoteBridgeTest";

    /// <summary>iPhone で表示を確かめるための内容 (日本語、空行、記号、空白、タブ、絵文字)</summary>
    private const string SampleBody = "2行目\n\n4行目 (3 行目は空行)\n記号 < > & \" ' と &amp;\n  行頭の空白 2 つ と  続く空白\n\tタブ\n絵文字 😀👨‍👩‍👧";

    [ImapFact]
    public async Task メモを作って読み戻し_更新すると古い版がゴミ箱へ移る()
    {
        var (client, store) = await ConnectAsync();
        using var _ = client;
        var title = $"NoteBridge から作成 {DateTime.Now:yyyy-MM-dd HHmmss}";

        var created = await store.CreateAsync(title + "\n" + SampleBody);
        output.WriteLine($"作成: {title} ({created.Uuid}, UID {created.Uid})");

        var listed = (await store.ListAsync()).Single(n => n.Uuid == created.Uuid);
        listed.OlderUids.Should().BeEmpty();
        (await store.GetAsync(listed)).Text.Should().Be(title + "\n" + SampleBody);

        var updatedText = title + "\n" + SampleBody + "\n更新した行";
        var updated = await store.UpdateAsync(listed, updatedText);
        output.WriteLine($"更新: UID {listed.Uid} → {updated.Uid}");

        var relisted = (await store.ListAsync()).Single(n => n.Uuid == created.Uuid);
        relisted.Uid.Should().Be(updated.Uid);
        relisted.OlderUids.Should().BeEmpty();
        var reread = await store.GetAsync(relisted);
        reread.Text.Should().Be(updatedText);
        reread.CreatedAt.Should().NotBeNull();

        // 古い版がゴミ箱に入っている (Gmail の検索に反映されるまで少し待つ)
        var trash = client.GetFolder(SpecialFolder.Trash)!;
        await trash.OpenAsync(FolderAccess.ReadOnly);
        IList<UniqueId> inTrash = [];
        for (var i = 0; i < 10 && inTrash.Count == 0; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            inTrash = await trash.SearchAsync(SearchQuery.HeaderContains(NoteMessage.UuidHeader, created.Uuid));
        }
        output.WriteLine($"ゴミ箱の古い版: {inTrash.Count} 件");
        inTrash.Should().HaveCount(1);

        await client.DisconnectAsync(true);
    }

    [ImapFact]
    public async Task 一覧のあとに追加された版があれば_追加の直後でも上書きしない()
    {
        // Gmail の SEARCH は追加の直後のメッセージを拾わないことがある (フェーズ 2 の実機確認で、iPhone の版を見落とした)
        var (client, store) = await ConnectAsync();
        using var _ = client;
        var title = $"NoteBridge 版の確認 {DateTime.Now:yyyy-MM-dd HHmmss}";
        var created = await store.CreateAsync(title + "\n1");
        var stale = (await store.ListAsync()).Single(n => n.Uuid == created.Uuid);

        // iPhone で編集されたことにする (別の版が追加される)
        var latest = await store.UpdateAsync(stale, title + "\n2");

        var overwrite = () => store.UpdateAsync(stale, title + "\n3");
        await overwrite.Should().ThrowAsync<RemoteNoteChangedException>();
        var listed = (await store.ListAsync()).Single(n => n.Uuid == created.Uuid);
        listed.Uid.Should().Be(latest.Uid);
        (await store.GetAsync(listed)).Text.Should().Be(title + "\n2");

        // 後片付け (ゴミ箱へ移す)
        await store.TrashAsync(listed);
        await client.DisconnectAsync(true);
    }

    [ImapFact]
    public async Task 別の接続で追加された版も_更新の直前に見つけて上書きしない()
    {
        // iPhone は別の接続で版を追加する。フォルダーを開いたままの接続から、それが見えるかを確かめる
        var (client, store) = await ConnectAsync();
        var (iPhoneClient, iPhone) = await ConnectAsync();
        using var _ = client;
        using var __ = iPhoneClient;
        var title = $"NoteBridge 別接続の確認 {DateTime.Now:yyyy-MM-dd HHmmss}";
        var created = await store.CreateAsync(title + "\n1");
        var stale = (await store.ListAsync()).Single(n => n.Uuid == created.Uuid);

        // 別の接続で編集する (iPhone の代わり)
        var fromIPhone = (await iPhone.ListAsync()).Single(n => n.Uuid == created.Uuid);
        var latest = await iPhone.UpdateAsync(fromIPhone, title + "\n2");
        output.WriteLine($"別の接続で更新: UID {fromIPhone.Uid} → {latest.Uid}");

        var overwrite = () => store.UpdateAsync(stale, title + "\n3");
        await overwrite.Should().ThrowAsync<RemoteNoteChangedException>();

        // 後片付け (ゴミ箱へ移す)
        await iPhone.TrashAsync((await iPhone.ListAsync()).Single(n => n.Uuid == created.Uuid));
        await client.DisconnectAsync(true);
        await iPhoneClient.DisconnectAsync(true);
    }

    [ImapFact]
    public async Task 別の接続でメモを追加すると_IMAP_IDLEで変化の知らせを受け取る()
    {
        // iPhone が版を足したことを、IDLE で待っている接続が知らされるかを確かめる (フェーズ 4)
        var (client, store) = await ConnectAsync();
        using var _ = client;
        var watcher = new ImapIdleWatcher(async _ => (await ConnectAsync()).Client, TestFolder, NullLogger.Instance);
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        watcher.Changed += () => changed.TrySetResult();
        using var stop = new CancellationTokenSource();
        var running = Task.Run(() => watcher.RunAsync(stop.Token));

        // IDLE に入るまで待ってから、別の接続でメモを追加する (iPhone の代わり)
        await Task.Delay(TimeSpan.FromSeconds(5));
        var title = $"NoteBridge IDLE の確認 {DateTime.Now:yyyy-MM-dd HHmmss}";
        var started = DateTime.Now;
        var created = await store.CreateAsync(title + "\n1");

        // Gmail は IDLE 中の知らせを 30〜80 秒ほど遅らせるが、IDLE を 10 秒ごとにかけ直すので、ふつうは 10 秒ほどで届く。
        // Gmail 側の反映がまれに遅れる (45 秒を超えたことがある) ため、テストでは 90 秒まで待つ
        var completed = await Task.WhenAny(changed.Task, Task.Delay(TimeSpan.FromSeconds(90)));
        output.WriteLine(completed == changed.Task
            ? $"知らせを受け取るまで: {(DateTime.Now - started).TotalSeconds:F1} 秒"
            : "90 秒たっても知らせが来ませんでした");

        // 後片付け (ゴミ箱へ移す)
        await store.TrashAsync((await store.ListAsync()).Single(n => n.Uuid == created.Uuid));
        await stop.CancelAsync();
        await running;
        await client.DisconnectAsync(true);

        completed.Should().Be(changed.Task, "別の接続で追加したメッセージは、IDLE で知らされる");
    }

    [ImapFact]
    public async Task フォルダーのメモをすべて読み戻して表示する()
    {
        var (client, store) = await ConnectAsync();
        using var _ = client;

        foreach (var note in await store.ListAsync())
        {
            var content = await store.GetAsync(note);
            output.WriteLine($"===== {content.Title} ({note.Uuid}, UID {note.Uid}{(content.IsReadOnly ? ", 読み取り専用" : "")})");
            output.WriteLine(content.Text);
        }

        await client.DisconnectAsync(true);
    }

    private static async Task<(ImapClient Client, ImapNoteStore Store)> ConnectAsync()
    {
        var imap = SettingsStore.Load(AppPaths.SettingsFile).Imap;
        var user = Environment.GetEnvironmentVariable("NOTEBRIDGE_TEST_USER");
        if (!string.IsNullOrWhiteSpace(user))
        {
            imap.UserName = user.Trim();
        }
        imap.UserName.Should().NotBeNullOrWhiteSpace("環境変数 NOTEBRIDGE_TEST_USER か settings.json の Imap.UserName が必要です");
        var password = WindowsCredentialStore.Read(WindowsCredentialStore.ImapTargetName(imap));
        password.Should().NotBeNull("notebridge credential set でアプリパスワードを保存してください");

        var client = await ImapConnection.ConnectAsync(imap, password!);
        return (client, new ImapNoteStore(client, TestFolder, imap.UserName, NullLogger.Instance));
    }
}
