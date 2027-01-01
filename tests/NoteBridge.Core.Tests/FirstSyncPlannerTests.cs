using Microsoft.Extensions.Logging.Abstractions;
using NoteBridge.Core.Local;
using NoteBridge.Core.Notes;
using NoteBridge.Core.State;
using NoteBridge.Core.Sync;

namespace NoteBridge.Core.Tests;

public sealed class FirstSyncPlannerTests : IDisposable
{
    private static readonly SyncServiceOptions Options = new(TimeSpan.FromHours(1), TimeSpan.Zero, DryRun: false)
    {
        InitialBackoff = TimeSpan.FromMilliseconds(20),
        MaxBackoff = TimeSpan.FromMinutes(5),
    };

    private readonly TempFolder _root = new();
    private readonly List<SyncFolderSession> _sessions = [];
    private readonly List<TimeSpan> _waits = [];
    private int _resets;
    private int _starts;

    public void Dispose()
    {
        _sessions.ForEach(s => s.Dispose());
        _root.Dispose();
    }

    private SyncFolderSession Session(string name, IMailNoteStore remote, bool createFolder = true)
    {
        var path = _root.File(name);
        if (createFolder)
        {
            Directory.CreateDirectory(path);
        }
        var local = new LocalFolderStore(path, [".txt"], TextFileFormat.ForNewFile("utf-8", "CRLF"), 10, retireHistoryFile: File.Delete);
        var state = new SyncStateRepository(_root.File(name + ".db"));
        var session = new SyncFolderSession(new SyncFolderSettings { LocalFolder = path, ImapFolder = "Notes/" + name }, name, state, isFirstSync: true, local,
            new SyncEngine(remote, local, state, new SyncOptions(), NullLogger.Instance));
        _sessions.Add(session);
        return session;
    }

    /// <param name="hasOtherFolders">ほかに、初回の同期が済んだ組がある</param>
    /// <param name="failed">失敗して待つ前に呼ぶ</param>
    private Task<IReadOnlyList<FirstSyncPlan>> PlanAsync(CancellationToken cancellationToken = default, bool hasOtherFolders = false, Action<Exception>? failed = null) =>
        FirstSyncPlanner.PlanAsync(_sessions, hasOtherFolders, Options, () => _resets++, NullLogger.Instance, () => _starts++, (ex, wait) =>
        {
            _waits.Add(wait);
            failed?.Invoke(ex);
        }, cancellationToken);

    [Fact]
    public async Task 接続できなければ_待ってからやり直し_つながったら結果を返す()
    {
        var remote = new InMemoryNoteStore();
        remote.SimulateNewNote("iPhone のメモ");
        Session("a", new FailingNoteStore(remote, failures: 3));

        var plans = await PlanAsync();

        plans.Should().ContainSingle();
        plans[0].Failure.Should().BeNull();
        plans[0].Plan.DryRun.Should().BeTrue();
        plans[0].Plan.Of(SyncActionKind.CreatedLocal).Should().ContainSingle(a => a.Title == "iPhone のメモ");
        Directory.GetFiles(_root.File("a")).Should().BeEmpty("調べるだけで、何も書かない");
        _waits.Select(w => w.TotalMilliseconds).Should().Equal(20, 40, 80);
        _resets.Should().Be(3, "接続し直すため");
        _starts.Should().Be(4);
    }

    [Fact]
    public async Task フォルダーが見つからない組は_その組の結果に理由を入れ_ほかの組を続ける()
    {
        var remote = new InMemoryNoteStore();
        remote.SimulateNewNote("メモ");
        Session("無い", new InMemoryNoteStore(), createFolder: false);
        Session("ある", remote);

        var plans = await PlanAsync();

        plans.Select(p => p.Folder).Should().Equal(_sessions);
        plans[0].Failure.Should().BeOfType<DirectoryNotFoundException>();
        plans[0].Plan.HasErrors.Should().BeTrue();
        SyncActionText.Describe(plans[0].Plan.Actions.Single()).Should().Be($"失敗: {plans[0].Failure!.Message}");
        plans[1].Failure.Should().BeNull();
        plans[1].Plan.Of(SyncActionKind.CreatedLocal).Should().ContainSingle();
        _waits.Should().BeEmpty();
    }

    [Fact]
    public async Task 同期できる組が1つも無ければ_理由を知らせて待ち_見えるようになったら結果を返す()
    {
        Session("a", new InMemoryNoteStore(), createFolder: false);
        Session("b", new InMemoryNoteStore(), createFolder: false);
        var failures = new List<Exception>();

        var plans = await PlanAsync(failed: ex =>
        {
            failures.Add(ex);
            if (failures.Count == 2)
            {
                Directory.CreateDirectory(_root.File("b"));
            }
        });

        failures.Should().HaveCount(2).And.AllBeOfType<DirectoryNotFoundException>();
        failures[0].Message.Should().Contain(_root.File("a"));
        _waits.Select(w => w.TotalMilliseconds).Should().Equal(20, 40);
        _resets.Should().Be(0, "接続の失敗ではない");
        plans.Select(p => p.Failure is null).Should().Equal(false, true);
    }

    [Fact]
    public async Task 初回の同期が済んだ組がほかにあれば_すべて失敗しても待たずに返す()
    {
        Session("a", new InMemoryNoteStore(), createFolder: false);

        var plans = await PlanAsync(hasOtherFolders: true);

        plans.Should().ContainSingle().Which.Failure.Should().BeOfType<DirectoryNotFoundException>();
        _waits.Should().BeEmpty("済んだ組の同期を止めない");
    }

    [Fact]
    public async Task つながるのを待っている間に取りやめたら_すぐに終わる()
    {
        // 認証の失敗は、上限 (5 分) まで待つ
        Session("a", new FailingNoteStore(new InMemoryNoteStore(), failures: int.MaxValue, isAuthenticationFailure: true));
        using var stop = new CancellationTokenSource();
        var planning = PlanAsync(stop.Token);
        for (var i = 0; i < 100 && _waits.Count == 0; i++)
        {
            await Task.Delay(20);
        }

        stop.Cancel();

        var wait = () => planning.WaitAsync(TimeSpan.FromSeconds(5));
        await wait.Should().ThrowAsync<OperationCanceledException>();
        _waits.Should().Equal(TimeSpan.FromMinutes(5));
    }

    /// <summary>決めた回数だけ、接続に失敗するメモの置き場</summary>
    private sealed class FailingNoteStore(IMailNoteStore inner, int failures, bool isAuthenticationFailure = false) : IMailNoteStore
    {
        private int _failuresLeft = failures;

        public Task<IReadOnlyList<RemoteNoteInfo>> ListAsync(CancellationToken cancellationToken = default) =>
            _failuresLeft-- > 0
                ? throw new NoteStoreConnectionException("接続できません。", new IOException("切断"), isAuthenticationFailure)
                : inner.ListAsync(cancellationToken);

        public Task<NoteContent> GetAsync(RemoteNoteInfo note, CancellationToken cancellationToken = default) => inner.GetAsync(note, cancellationToken);

        public Task<RemoteNoteInfo> CreateAsync(string text, CancellationToken cancellationToken = default) => inner.CreateAsync(text, cancellationToken);

        public Task<RemoteNoteInfo> UpdateAsync(RemoteNoteInfo note, string text, CancellationToken cancellationToken = default) => inner.UpdateAsync(note, text, cancellationToken);

        public Task<RemoteNoteInfo> KeepVersionAsync(RemoteNoteInfo note, uint uid, CancellationToken cancellationToken = default) => inner.KeepVersionAsync(note, uid, cancellationToken);

        public Task TrashAsync(RemoteNoteInfo note, CancellationToken cancellationToken = default) => inner.TrashAsync(note, cancellationToken);
    }
}
