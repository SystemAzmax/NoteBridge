using Microsoft.Extensions.Logging;
using NoteBridge.Core.Conversion;
using NoteBridge.Core.Local;
using NoteBridge.Core.Notes;
using NoteBridge.Core.Resources;
using NoteBridge.Core.State;

namespace NoteBridge.Core.Sync;

/// <summary>同期の設定</summary>
/// <param name="NewFileExtension">新しいメモから作るファイルの拡張子</param>
/// <param name="PropagateLocalDeletes">ファイルの削除をメモに反映する (メモをゴミ箱へ移す)</param>
/// <param name="DeleteAfterMissingCount">メモが続けて何回見当たらなければ削除と判断するか</param>
public sealed record SyncOptions(string NewFileExtension = ".txt", bool PropagateLocalDeletes = false, int DeleteAfterMissingCount = 2)
{
    /// <summary>
    /// 同じメモの版が複数並んでいるとき、競合と判断するまで待つ時間。
    /// iPhone は新しい版を追加してから古い版のラベルを外すので、その間だけ版が並んで見える
    /// </summary>
    public TimeSpan MultipleVersionsGrace { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// 対応付けの無いファイルが使用中などで読めないとき、読めるようになるのを待つ時間。
    /// 開いたままにするアプリもあるので、過ぎたら待たずに同期を続ける
    /// </summary>
    public TimeSpan UnknownFileGrace { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// 待つファイルが入れ替わっても、続けて待つ時間の上限 (使用中の新しいファイルが次々にできると、<see cref="UnknownFileGrace"/> が始まり直し続けるため)。
    /// 過ぎたら 1 回は待たずに同期する。前に待った同期からこれ以上あいたら (スリープや接続の失敗など)、続けて待っているとはみなさずに測り直す
    /// </summary>
    public TimeSpan UnknownFileMaxWait { get; init; } = TimeSpan.FromMinutes(10);

    public static SyncOptions From(NoteBridgeSettings settings) =>
        new(settings.NewFileExtension, settings.PropagateLocalDeletes);
}

/// <summary>
/// ファイルとメモを突き合わせて同期する (開発指示書 6.3〜6.7)。
/// 1 回の呼び出しでフル照合を 1 回行う。1 件ごとに状態 DB に保存し、1 件の失敗で全体を止めない。
/// </summary>
public sealed class SyncEngine
{
    private readonly IMailNoteStore _remote;
    private readonly LocalFolderStore _local;
    private readonly SyncStateRepository _state;
    private readonly SyncOptions _options;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;

    /// <summary>
    /// 前回の同期で見つけた、対応していない文字コードのファイルと、その内容のハッシュ (<see cref="LocalFolderStore.HashOfUnsupported"/>)。
    /// 同期のたびに知らせないためと、改名を見分けるために覚える
    /// </summary>
    private Dictionary<string, string?> _unsupported = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 前回の同期で、使用中などで読めなかった、対応付けの無いファイルと、続けて読めなくなった最初の時点
    /// (<see cref="TimeProvider.GetTimestamp"/>。時計を合わせ直しても、待つ時間が変わらないようにする)
    /// </summary>
    private Dictionary<string, long> _unknownSince = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>そのようなファイルを続けて待ち始めた時点と、最後に待った同期の時点。前回の同期で待っていなければ null</summary>
    private (long Started, long Last)? _waiting;

    public SyncEngine(IMailNoteStore remote, LocalFolderStore local, SyncStateRepository state, SyncOptions options, ILogger logger, TimeProvider? time = null)
    {
        _remote = remote ?? throw new ArgumentNullException(nameof(remote));
        _local = local ?? throw new ArgumentNullException(nameof(local));
        _state = state ?? throw new ArgumentNullException(nameof(state));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _time = time ?? TimeProvider.System;

        if (!_local.IsTargetExtension(_options.NewFileExtension))
        {
            throw new ArgumentException(string.Format(Strings.SyncEngineNewFileExtensionNotIncluded, _options.NewFileExtension), nameof(options));
        }
    }

    /// <summary>フル照合を 1 回行う</summary>
    /// <param name="dryRun">true なら何も書き込まず、することを報告するだけ</param>
    public async Task<SyncReport> SyncOnceAsync(bool dryRun, CancellationToken cancellationToken = default)
    {
        var report = new SyncReport(dryRun);
        await SyncOnceAsync(report, cancellationToken);
        return report;
    }

    /// <summary>
    /// フル照合を 1 回行い、したことを <paramref name="report"/> に入れる。
    /// 途中で打ち切って例外になっても、それまでにしたことが残る (状態は 1 件ごとに保存するので、競合などは次の同期では知らせない)
    /// </summary>
    public async Task SyncOnceAsync(SyncReport report, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        try
        {
            await new Run(this, report.DryRun, report).ExecuteAsync(cancellationToken);
        }
        catch
        {
            // 次の同期でもう一度知らせるものは除く (対応していない文字コードのファイルは、最後まで同期できたときに覚える)
            report.Actions.RemoveAll(a => a.Kind is SyncActionKind.Deferred or SyncActionKind.UnsupportedEncoding);
            throw;
        }
    }

    /// <summary>1 回の同期の作業状態</summary>
    private sealed class Run(SyncEngine engine, bool dryRun, SyncReport report)
    {
        private readonly Dictionary<string, LocalFile> _files = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _hashes = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>あるのに読めなかったファイル (使用中、読む権限が無い、対応していない文字コードなど)。削除されたとみなさず、この同期では比べない</summary>
        private readonly HashSet<string> _unreadablePaths = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>そのうち、対応していない文字コードのファイルと、その内容のハッシュ</summary>
        private readonly Dictionary<string, string?> _unsupported = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>そのうち、使用中などで、待てば読めるようになるはずのファイル</summary>
        private readonly HashSet<string> _busyPaths = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 対応付けの無い <see cref="_busyPaths"/> の 1 つ。無いか、待つ時間を過ぎていれば null。
        /// 名前を変えたファイルや、メモと同じ内容のファイルかもしれないので、ある間は、無いファイルを削除とみなさず、メモからファイルを作らない
        /// </summary>
        private string? _unknownFile;

        /// <summary>この同期で作る予定のファイル名 (ドライランで同じ名前を 2 回選ばないため)</summary>
        private readonly HashSet<string> _plannedNames = new(StringComparer.OrdinalIgnoreCase);

        private List<string> _untracked = [];

        /// <summary>
        /// 対応付けのあるメモが 1 件も一覧に無い。一覧が一時的に空になっただけかもしれないので、ファイルを trash へ移さない
        /// </summary>
        private bool _holdDeletes;

        private SyncReport Report { get; } = report;

        private IMailNoteStore Remote => engine._remote;

        private LocalFolderStore Local => engine._local;

        private SyncOptions Options => engine._options;

        public async Task ExecuteAsync(CancellationToken cancellationToken)
        {
            var entries = engine._state.GetAll();
            // 同期の対象でないファイル (選んでいない、拡張子を外したなど) は、一覧に出ない。
            // 削除されたとみなさないよう、対応付けはそのまま残し、比べない (対象に戻したら続きから同期する)
            var active = entries.Where(e => !e.IsDeleted && Local.IsTargetName(e.RelativePath)).ToList();
            var knownUuids = entries.Select(e => e.NoteUuid).ToHashSet(StringComparer.OrdinalIgnoreCase);

            var remoteNotes = await Remote.ListAsync(cancellationToken);
            var remoteByUuid = remoteNotes.ToDictionary(n => n.Uuid, StringComparer.OrdinalIgnoreCase);

            ReadLocalFiles();
            var trackedPaths = active.Select(e => e.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _untracked = _files.Keys.Where(p => !trackedPaths.Contains(p)).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();

            _unknownFile = FindUnknownFile(trackedPaths);
            DetectRenames(active, trackedPaths);

            _holdDeletes = active.Count >= 2 && active.All(e => !remoteByUuid.ContainsKey(e.NoteUuid));
            if (_holdDeletes)
            {
                engine._logger.LogWarning("対応付けのあるメモが 1 件も見つからないので、ファイルを消さずに待ちます ({Count} 件)", active.Count);
            }

            foreach (var entry in active)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_unreadablePaths.Contains(entry.RelativePath))
                {
                    continue;
                }
                await GuardAsync(entry.RelativePath, entry.NoteUuid, null,
                    () => SyncEntryAsync(entry, remoteByUuid.GetValueOrDefault(entry.NoteUuid), _files.GetValueOrDefault(entry.RelativePath), cancellationToken));
            }

            foreach (var note in remoteNotes.Where(n => !knownUuids.Contains(n.Uuid)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Local.SelectsAllFiles)
                {
                    await GuardAsync(null, note.Uuid, null, () => CreateLocalAsync(note, createFile: true, cancellationToken));
                }
                else if (_untracked.Count > 0)
                {
                    // 同期するファイルを選んでいるときは、新しいメモからファイルを作らない。
                    // 選んだファイルと同じ内容のメモがあれば対応付ける (メモを重ねて作らない)。
                    // 対応付けの無いファイルが無ければ、メモの本文を読みに行かない
                    await GuardAsync(null, note.Uuid, null, () => CreateLocalAsync(note, createFile: false, cancellationToken));
                }
            }

            foreach (var path in _untracked.ToList())
            {
                cancellationToken.ThrowIfCancellationRequested();
                await GuardAsync(path, null, null, () => CreateRemoteAsync(path, cancellationToken));
            }

            Report.UnsupportedFiles.AddRange(_unsupported.Keys);
            if (!dryRun)
            {
                KeepUnsupportedSeenBefore();
                engine._unsupported = _unsupported;
            }
        }

        private void ReadLocalFiles()
        {
            foreach (var path in Local.ListFiles())
            {
                try
                {
                    var file = Local.Read(path);
                    if (file is not null)
                    {
                        _files[path] = file;
                        _hashes[path] = TextNormalizer.Hash(file.Text);
                    }
                    else
                    {
                        // 一覧のあとに消えた。ほんとうに無くなったかは、次の同期の一覧で分かる
                        AddBusy(path, Strings.SyncDetailFileDisappeared);
                    }
                }
                catch (TextEncodingException)
                {
                    // 読み違えて壊さないように同期しない。UTF-8 などで保存し直されたら、続きから同期する
                    _unreadablePaths.Add(path);
                    _unsupported[path] = Local.HashOfUnsupported(path);
                    if (!engine._unsupported.ContainsKey(path))
                    {
                        Add(SyncActionKind.UnsupportedEncoding, path, null, null);
                        engine._logger.LogWarning("対応していない文字コードのファイルなので、同期しません: {Path}", path);
                    }
                }
                catch (IOException ex)
                {
                    // エディターが保存中などで読めない。次の同期で読む
                    AddBusy(path, ex.Message);
                }
                catch (UnauthorizedAccessException ex)
                {
                    AddUnreadable(path, ex, ex.Message);
                }
                catch (ArgumentException ex)
                {
                    // 正規化できない文字 (U+FFFE) がある
                    _files.Remove(path);
                    AddUnreadable(path, ex, Strings.LocalFileInvalidCharacters);
                }
            }
            // 読んでいる途中でフォルダーが見えなくなると、残りのファイルは「無い」ことになる。削除とみなさず、この組の同期を打ち切る
            Local.EnsureRootExists();
        }

        /// <summary>今は読めないが、待てば読めるようになるはずのファイル。次の同期に回す</summary>
        private void AddBusy(string path, string detail)
        {
            _unreadablePaths.Add(path);
            _busyPaths.Add(path);
            Add(SyncActionKind.Deferred, path, null, null, detail);
        }

        /// <summary><see cref="_unknownFile"/> を決め、待ち始めた時点を次の同期のために覚える</summary>
        private string? FindUnknownFile(HashSet<string> trackedPaths)
        {
            var now = engine._time.GetTimestamp();
            var since = _busyPaths.Where(p => !trackedPaths.Contains(p))
                .ToDictionary(p => p, p => engine._unknownSince.GetValueOrDefault(p, now), StringComparer.OrdinalIgnoreCase);
            var file = since.Where(p => engine._time.GetElapsedTime(p.Value, now) < Options.UnknownFileGrace)
                .Select(p => p.Key).Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            // 前に待った同期から長くあいていたら、続けて待っているとはみなさない
            var waitingSince = engine._waiting is { } waiting && engine._time.GetElapsedTime(waiting.Last, now) < Options.UnknownFileMaxWait
                ? waiting.Started
                : now;
            if (engine._time.GetElapsedTime(waitingSince, now) >= Options.UnknownFileMaxWait)
            {
                file = null;
            }
            if (!dryRun)
            {
                engine._unknownSince = since;
                engine._waiting = file is null ? null : (waitingSince, now);
            }
            return file;
        }

        /// <summary>
        /// 前回の同期で見つけた、対応していない文字コードのファイルのうち、今回は確かめられなかったものを、続けて覚えておく。
        /// 使用中で読めないものと、待っている間は、無くなったもの (改名した先が使用中かもしれず、読めたときに見分けるのに使う)
        /// </summary>
        private void KeepUnsupportedSeenBefore()
        {
            foreach (var (path, hash) in engine._unsupported)
            {
                if (_busyPaths.Contains(path) || (_unknownFile is not null && !_files.ContainsKey(path)))
                {
                    _unsupported.TryAdd(path, hash);
                }
            }
        }

        /// <summary>待つ理由と、待ったあとにすることを、確認の画面とログに出す文にする</summary>
        private string WaitingDetail(string format) => string.Format(format, _unknownFile, Options.UnknownFileGrace.TotalMinutes);

        /// <summary>待っても読めるようにならないファイル。そのファイルだけのエラーにして、ほかのファイルの同期は続ける</summary>
        private void AddUnreadable(string path, Exception exception, string detail)
        {
            _unreadablePaths.Add(path);
            Add(SyncActionKind.Error, path, null, null, detail);
            engine._logger.LogError(exception, "ファイルを読めません: {Path}", path);
        }

        /// <summary>
        /// 対応付けのあるファイルが無くなり、同じ内容の対応付けの無いファイルがあれば、改名とみなす。
        /// 対応していない文字コードのファイルどうしでも見分ける (削除とみなすと、設定によってはメモをゴミ箱へ移してしまうため)
        /// </summary>
        private void DetectRenames(List<SyncEntry> active, HashSet<string> trackedPaths)
        {
            foreach (var entry in active)
            {
                if (_files.ContainsKey(entry.RelativePath) || _unreadablePaths.Contains(entry.RelativePath) || entry.LocalHash is null
                    || Local.Exists(entry.RelativePath))
                {
                    continue;
                }
                var renamed = _untracked.FirstOrDefault(p => _hashes[p] == entry.LocalHash);
                if (renamed is not null)
                {
                    _untracked.Remove(renamed);
                }
                else
                {
                    var lastSeen = engine._unsupported.GetValueOrDefault(entry.RelativePath);
                    renamed = _unsupported.FirstOrDefault(u => !trackedPaths.Contains(u.Key)
                        && u.Value is not null && (u.Value == entry.LocalHash || u.Value == lastSeen)).Key;
                    if (renamed is null)
                    {
                        continue;
                    }
                    trackedPaths.Add(renamed);
                }
                var oldPath = entry.RelativePath;
                entry.RelativePath = renamed;
                Add(SyncActionKind.Renamed, renamed, entry.NoteUuid, null, $"{oldPath} → {renamed}");
                Save(entry);
            }
        }

        private async Task SyncEntryAsync(SyncEntry entry, RemoteNoteInfo? note, LocalFile? file, CancellationToken cancellationToken)
        {
            var path = entry.RelativePath;
            var wasReadOnly = entry.IsReadOnly;

            if (file is null)
            {
                if (Local.Exists(path))
                {
                    // 一覧に出なかっただけで、ファイルはある (隠しファイルにした、一覧のあとに戻したなど)。
                    // 削除とはみなさず、メモが見当たらなくても数えない (一覧に出るようになったら、続きから同期する)
                    return;
                }
                // ドライブが外れるなどでフォルダーごと見えなくなったときも、ここに来る。削除とはみなさない
                Local.EnsureRootExists();
                if (_unknownFile is not null)
                {
                    // 名前を変えたファイルが、使用中で読めないだけかもしれない
                    Add(SyncActionKind.Deferred, path, entry.NoteUuid, null, WaitingDetail(Strings.SyncDetailWaitingBeforeDelete));
                    return;
                }
            }
            if (note is null)
            {
                if (_holdDeletes)
                {
                    // 数えない。メモが一覧に戻れば、そのまま同期を続ける
                    Add(SyncActionKind.RemoteMissing, path, entry.NoteUuid, null, Strings.SyncDetailAllNotesMissing);
                    return;
                }
                entry.MissingCount++;
                if (entry.MissingCount < Options.DeleteAfterMissingCount)
                {
                    Add(SyncActionKind.RemoteMissing, path, entry.NoteUuid, null, string.Format(Strings.SyncDetailMissingCount, entry.MissingCount));
                    Save(entry);
                    return;
                }
                if (file is not null && _hashes[path] != entry.BaseHash)
                {
                    // 前回の同期のあとにファイルを変えている。消さずに対応付けを外し、ファイルから新しいメモを作る
                    entry.IsDeleted = true;
                    entry.LastSyncedAt = engine._time.GetUtcNow();
                    Add(SyncActionKind.RemoteMissing, path, entry.NoteUuid, null, Strings.SyncDetailMissingKeptChanged);
                    Save(entry);
                    _untracked.Add(path);
                    return;
                }
                if (file is not null && !dryRun)
                {
                    Local.MoveToTrash(path);
                }
                entry.IsDeleted = true;
                entry.LastSyncedAt = engine._time.GetUtcNow();
                Add(SyncActionKind.DeletedLocal, path, entry.NoteUuid, null);
                Save(entry);
                return;
            }
            entry.MissingCount = 0;

            if (file is null)
            {
                if (Options.PropagateLocalDeletes)
                {
                    if (!dryRun)
                    {
                        await Remote.TrashAsync(note, cancellationToken);
                    }
                    Add(SyncActionKind.DeletedRemote, path, entry.NoteUuid, null);
                }
                else
                {
                    Add(SyncActionKind.LocalDeleteNotPropagated, path, entry.NoteUuid, null);
                }
                entry.IsDeleted = true;
                entry.LastSyncedAt = engine._time.GetUtcNow();
                Save(entry);
                return;
            }

            var localHash = _hashes[path];
            if (note.OlderUids.Count > 0)
            {
                // 同じメモの版がフォルダーに複数ある。iPhone の保存の途中なら、すぐに 1 つに戻る
                var now = engine._time.GetUtcNow();
                entry.MultipleVersionsSince ??= now;
                if (now - entry.MultipleVersionsSince.Value < Options.MultipleVersionsGrace)
                {
                    Add(SyncActionKind.Deferred, path, entry.NoteUuid, null, Strings.SyncDetailMultipleVersionsDeferred);
                    Save(entry);
                    return;
                }
                await SyncMultipleVersionsAsync(entry, note, file, localHash, cancellationToken);
                return;
            }
            entry.MultipleVersionsSince = null;

            NoteContent? content = null;
            string remoteHash;
            if (entry.RemoteHash is not null && entry.ImapUid == note.Uid && entry.UidValidity == note.UidValidity)
            {
                // 前回と同じ版。本文は読まない
                remoteHash = entry.RemoteHash;
            }
            else
            {
                // 版が変わった、または UIDVALIDITY が変わった。本文を読んで UUID の対応のまま比べる
                content = await Remote.GetAsync(note, cancellationToken);
                remoteHash = TextNormalizer.Hash(content.Text);
                entry.IsReadOnly = content.IsReadOnly;
            }

            async Task<NoteContent> GetContentAsync() => content ??= await Remote.GetAsync(note, cancellationToken);

            var localChanged = localHash != entry.BaseHash;
            var remoteChanged = remoteHash != entry.BaseHash;
            // 読み取り専用のメモは上書きできないので、ファイルを編集していなければ、競合を続けずに下で iPhone の内容を反映する
            // (版が 1 つに戻るのが遅れただけでも競合になり、続けると iPhone で編集するたびに競合ファイルが増えるため)
            if (entry.IsInConflict && !(entry.IsReadOnly && !localChanged && remoteChanged))
            {
                var listed = note;
                note = await ContinueConflictAsync(entry, note, file, localHash, remoteHash,
                    async () => [new RemoteVersion(listed.Uid, await GetContentAsync(), remoteHash)], cancellationToken);
                var conflictSeenHash = content is null ? localHash : ApplyReadOnly(path, content, wasReadOnly, localHash, remoteHash);
                remoteHash = entry.ConflictLocalHash is null ? localHash : remoteHash;
                Record(entry, note, conflictSeenHash, remoteHash);
                return;
            }

            if (localChanged && !remoteChanged)
            {
                if (entry.IsReadOnly)
                {
                    Add(SyncActionKind.ReadOnlySkipped, path, entry.NoteUuid, null);
                    engine._logger.LogWarning("読み取り専用のメモなので、ファイルの変更を反映しません: {Path} ({Uuid})", path, entry.NoteUuid);
                }
                else
                {
                    if (!dryRun)
                    {
                        note = await Remote.UpdateAsync(note, file.Text, cancellationToken);
                    }
                    entry.BaseHash = localHash;
                    remoteHash = localHash;
                    Add(SyncActionKind.UpdatedRemote, path, entry.NoteUuid, NoteMessage.TitleOf(file.Text));
                }
            }
            else if (!localChanged && remoteChanged)
            {
                var remoteContent = await GetContentAsync();
                var text = TextNormalizer.KeepUnchangedLines(file.Text, remoteContent.Text);
                if (!dryRun)
                {
                    // 読んだあとに利用者がファイルを保存していたら、上書きせずに次の同期で比べ直す
                    if (!IsUnchanged(path, localHash))
                    {
                        Add(SyncActionKind.Deferred, path, entry.NoteUuid, null, Strings.SyncDetailChangedDuringSync);
                        // 見つかった回数の数え直しなどは残す (ハッシュは変えず、次の同期で比べ直す)。
                        // 読み取り専用かは元に戻す (次の同期で、読み取り専用になったことを知らせるため)
                        entry.IsReadOnly = wasReadOnly;
                        Save(entry);
                        return;
                    }
                    Local.Overwrite(path, text);
                    SetReadOnly(path, remoteContent.IsReadOnly);
                }
                localHash = remoteHash;
                entry.BaseHash = remoteHash;
                entry.ConflictLocalHash = null;
                entry.ConflictRemoteHash = null;
                Add(SyncActionKind.UpdatedLocal, path, entry.NoteUuid, remoteContent.Title);
                WarnIfEncodingChanged(path, file.Format, text, entry.NoteUuid, remoteContent.Title);
                WarnIfReadOnly(path, remoteContent, wasReadOnly);
            }
            else if (localChanged && remoteChanged)
            {
                if (localHash == remoteHash)
                {
                    entry.BaseHash = localHash;
                    Add(SyncActionKind.Merged, path, entry.NoteUuid, null);
                }
                else
                {
                    AddConflictFile(entry, file, new RemoteVersion(note.Uid, await GetContentAsync(), remoteHash));
                    entry.ConflictLocalHash = localHash;
                    entry.ConflictRemoteHash = remoteHash;
                }
            }

            // メモの内容をファイルに書いたとき (!localChanged && remoteChanged) は、そこで済ませている
            var seenHash = localHash;
            if (content is not null && (localChanged || !remoteChanged))
            {
                seenHash = ApplyReadOnly(path, content, wasReadOnly, localHash, remoteHash);
            }
            else if (content is null && !dryRun && entry.IsReadOnly && !localChanged && !remoteChanged && entry.LocalHash != localHash)
            {
                // 違う内容なので属性を付けなかったファイルが、メモと同じ内容に戻った (メモは変わっていないので、本文は読んでいない)
                seenHash = MarkReadOnly(path, localHash);
            }
            Record(entry, note, seenHash, remoteHash);
        }

        /// <summary>
        /// 同じメモの版が複数並んだまま (iPhone と NoteBridge が同時に書いた分岐など)。
        /// どの版が新しい内容かは決められないので競合として扱い、ファイルとも前回の内容とも違う版を、すべて競合ファイルに残す。
        /// </summary>
        private async Task SyncMultipleVersionsAsync(SyncEntry entry, RemoteNoteInfo note, LocalFile file, string localHash, CancellationToken cancellationToken)
        {
            var path = entry.RelativePath;
            var versions = await GetVersionsAsync(note, cancellationToken);
            var remoteHash = CombinedHash(versions);
            var wasReadOnly = entry.IsReadOnly;
            entry.IsReadOnly = versions.Any(v => v.Content.IsReadOnly);
            // ファイルの内容をどうするかが決まるまで、属性は付けない (普通のメモに戻ったときに外すだけにする)
            if (!dryRun && wasReadOnly && !entry.IsReadOnly)
            {
                SetReadOnly(path, false);
            }
            // 知らせるのは、状態を保存する直前にする (先に知らせると、競合ファイルを作れない間、同期のたびに知らせることになるため)
            void RecordVersions(RemoteNoteInfo recorded, string? recordedHash)
            {
                WarnIfReadOnly(path, (versions.LastOrDefault(v => v.Content.IsReadOnly) ?? versions[^1]).Content, wasReadOnly);
                Record(entry, recorded, localHash, recordedHash);
            }

            if (entry.IsInConflict)
            {
                note = await ContinueConflictAsync(entry, note, file, localHash, remoteHash, () => Task.FromResult(versions), cancellationToken);
                // 版が並んでいる間は、RemoteHash (1 つの版のハッシュ) を覚えない
                RecordVersions(note, entry.IsInConflict ? null : localHash);
                return;
            }

            var divergent = versions.Where(v => v.Hash != localHash && v.Hash != entry.BaseHash).DistinctBy(v => v.Hash).ToList();
            if (divergent.Count == 0)
            {
                // どの版もファイルか前回の内容と同じ。ファイルの内容で 1 つにまとめる
                if (entry.IsReadOnly)
                {
                    RecordVersions(note, null);
                    return;
                }
                if (!dryRun)
                {
                    note = await MergeVersionsAsync(note, versions, file, localHash, cancellationToken);
                }
                entry.BaseHash = localHash;
                entry.MultipleVersionsSince = null;
                Add(SyncActionKind.Merged, path, entry.NoteUuid, NoteMessage.TitleOf(file.Text), Strings.SyncDetailMultipleVersionsMerged);
                RecordVersions(note, localHash);
                return;
            }

            foreach (var version in divergent)
            {
                AddConflictFile(entry, file, version);
            }
            entry.ConflictLocalHash = localHash;
            entry.ConflictRemoteHash = remoteHash;
            RecordVersions(note, null);
        }

        /// <summary>
        /// メモを、ファイルの内容の 1 つの版にする。同じ内容の版がもうあれば、足さずにそれを残す。
        /// 足すと、ゴミ箱へ移すのに失敗し続けるときに、同期のたびに版が増え続けるため
        /// </summary>
        private async Task<RemoteNoteInfo> MergeVersionsAsync(RemoteNoteInfo note, IReadOnlyList<RemoteVersion> versions, LocalFile file, string localHash, CancellationToken cancellationToken) =>
            versions.Where(v => v.Hash == localHash).MaxBy(v => v.Uid) is { } same
                ? await Remote.KeepVersionAsync(note, same.Uid, cancellationToken)
                : await Remote.UpdateAsync(note, file.Text, cancellationToken);

        /// <summary>
        /// 競合中のメモ。ファイルが競合したときのままなら同期を止め、メモがまた変わったら、増えた版を競合ファイルに足す。
        /// ファイルが保存し直され、メモが変わっていなければ、ファイルの内容でメモを更新して競合を終える。
        /// メモがもうファイルと同じ内容なら、どちらが変わっていても競合を終える (読み取り専用のメモは、版が 1 つのときだけ)。
        /// </summary>
        private async Task<RemoteNoteInfo> ContinueConflictAsync(SyncEntry entry, RemoteNoteInfo note, LocalFile file, string localHash, string remoteHash,
            Func<Task<IReadOnlyList<RemoteVersion>>> getVersionsAsync, CancellationToken cancellationToken)
        {
            var path = entry.RelativePath;
            // 競合を終える更新が、サーバーでは済んだのに返事が届かなかったときも、ここで終える (メモがまた変わったとみなすと、競合中のまま残る)
            // 読み取り専用のメモは、並んだ版を動かさないので、版が 1 つのときだけにする
            var isSame = remoteHash == localHash && (!entry.IsReadOnly || note.OlderUids.Count == 0);
            if (!isSame && remoteHash != entry.ConflictRemoteHash)
            {
                // ファイルも保存し直されていても、メモは上書きしない (メモの新しい内容を見てから決めてもらう)
                var versions = await getVersionsAsync();
                var seenUid = entry.UidValidity == note.UidValidity ? entry.ImapUid : null;
                foreach (var version in versions.Where(v => (seenUid is null || v.Uid > seenUid) && v.Hash != localHash).DistinctBy(v => v.Hash))
                {
                    AddConflictFile(entry, file, version);
                }
                entry.ConflictLocalHash = localHash;
                entry.ConflictRemoteHash = remoteHash;
                return note;
            }
            if (!isSame && localHash == entry.ConflictLocalHash)
            {
                return note;
            }

            if (entry.IsReadOnly && !isSame)
            {
                // 読み取り専用のメモは上書きできない。競合を続け、保存し直されたファイルを新しい基準にする
                entry.ConflictLocalHash = localHash;
                Add(SyncActionKind.ReadOnlySkipped, path, entry.NoteUuid, null);
                return note;
            }

            if (!dryRun)
            {
                note = await MergeVersionsAsync(note, await getVersionsAsync(), file, localHash, cancellationToken);
            }
            entry.BaseHash = localHash;
            entry.ConflictLocalHash = null;
            entry.ConflictRemoteHash = null;
            entry.MultipleVersionsSince = null;
            Add(SyncActionKind.ConflictResolved, path, entry.NoteUuid, NoteMessage.TitleOf(file.Text));
            return note;
        }

        /// <summary>対応付けの無いメモからファイルを作る。同じ内容のファイルがあれば対応付けるだけにする</summary>
        /// <param name="createFile">false なら、同じ内容のファイルが無くてもファイルを作らない (同期するファイルを選んでいるとき)</param>
        private async Task CreateLocalAsync(RemoteNoteInfo note, bool createFile, CancellationToken cancellationToken)
        {
            if (createFile && _unknownFile is not null && _untracked.Count == 0 && !dryRun)
            {
                // 比べるファイルが無いので、本文は読まない (読めるようになるまで、同期のたびに読み直すことになるため)
                Add(SyncActionKind.Deferred, null, note.Uuid, null, WaitingDetail(Strings.SyncDetailWaitingBeforeCreate));
                return;
            }
            var content = await Remote.GetAsync(note, cancellationToken);
            if (content.Text.Length == 0)
            {
                if (createFile)
                {
                    Add(SyncActionKind.EmptyNoteSkipped, null, note.Uuid, null);
                }
                return;
            }

            var hash = TextNormalizer.Hash(content.Text);
            var match = _untracked.FirstOrDefault(p => _hashes[p] == hash);
            if (match is not null)
            {
                _untracked.Remove(match);
                var linked = NewEntry(note, match, hash, content.IsReadOnly);
                if (!dryRun && content.IsReadOnly)
                {
                    linked.LocalHash = MarkReadOnly(match, hash);
                }
                Add(SyncActionKind.Linked, match, note.Uuid, content.Title);
                Report.LinkedHashes[match] = hash;
                WarnIfReadOnly(match, content);
                Save(linked);
                return;
            }
            if (!createFile)
            {
                return;
            }
            if (_unknownFile is not null)
            {
                // 使用中で読めないファイルが、このメモと同じ内容かもしれない
                Add(SyncActionKind.Deferred, null, note.Uuid, content.Title, WaitingDetail(Strings.SyncDetailWaitingBeforeCreate));
                return;
            }

            var baseName = FileNameGenerator.FromTitle(content.Title);
            string path;
            if (dryRun)
            {
                path = FileNameGenerator.MakeUnique(baseName, Options.NewFileExtension, c => Local.Exists(c) || _plannedNames.Contains(c));
            }
            else
            {
                path = Local.CreateNew(baseName, Options.NewFileExtension, content.Text, reservedNames: _plannedNames);
                if (content.IsReadOnly)
                {
                    SetReadOnly(path, true);
                }
            }
            _plannedNames.Add(path);

            Add(SyncActionKind.CreatedLocal, path, note.Uuid, content.Title);
            WarnIfEncodingChanged(path, Local.NewFileFormat, content.Text, note.Uuid, content.Title);
            WarnIfReadOnly(path, content);
            Save(NewEntry(note, path, hash, content.IsReadOnly));
        }

        /// <summary>対応付けの無いファイルからメモを作る。1 行目が空ならファイル名を 1 行目に入れる (開発指示書 6.4)</summary>
        private async Task CreateRemoteAsync(string path, CancellationToken cancellationToken)
        {
            var file = _files[path];
            var text = file.Text;
            if (string.IsNullOrWhiteSpace(NoteMessage.FirstLineOf(text)))
            {
                var title = Path.GetFileNameWithoutExtension(path);
                text = TextNormalizer.Normalize(text).Length == 0 ? title : title + "\n" + text;
                if (!dryRun)
                {
                    // 読んだあとに利用者がファイルを保存していたら、上書きせずに次の同期でメモを作る
                    if (!IsUnchanged(path, _hashes[path]))
                    {
                        Add(SyncActionKind.Deferred, path, null, null, Strings.SyncDetailChangedDuringSync);
                        return;
                    }
                    Local.Overwrite(path, text);
                }
                // メモを作る前に知らせる (作る途中で接続が切れると、次の同期ではもう書き換わっていて、知らせられないため)
                WarnIfEncodingChanged(path, file.Format, text, null, NoteMessage.TitleOf(text));
            }

            var hash = TextNormalizer.Hash(text);
            RemoteNoteInfo? note = null;
            if (!dryRun)
            {
                note = await Remote.CreateAsync(text, cancellationToken);
            }
            Add(SyncActionKind.CreatedRemote, path, note?.Uuid, NoteMessage.TitleOf(text));
            Report.LinkedHashes[path] = hash;
            if (note is not null)
            {
                Save(NewEntry(note, path, hash, isReadOnly: false));
            }
        }

        /// <summary>メモの版の内容を競合ファイルに保存する (ファイルはそのまま残す)</summary>
        private void AddConflictFile(SyncEntry entry, LocalFile file, RemoteVersion version)
        {
            var text = TextNormalizer.KeepUnchangedLines(file.Text, version.Content.Text);
            var conflictPath = WriteConflictFile(entry.RelativePath, file.Format, text);
            Add(SyncActionKind.Conflict, entry.RelativePath, entry.NoteUuid, version.Content.Title, conflictPath);
            engine._logger.LogWarning("競合しました。メモの内容を {ConflictPath} に保存しました: {Path} ({Uuid} UID {Uid})",
                conflictPath, entry.RelativePath, entry.NoteUuid, version.Uid);
            WarnIfEncodingChanged(conflictPath, file.Format, text, entry.NoteUuid, version.Content.Title);
        }

        /// <summary>フォルダーに並んでいる版をすべて読む (UID の小さい順)</summary>
        private async Task<IReadOnlyList<RemoteVersion>> GetVersionsAsync(RemoteNoteInfo note, CancellationToken cancellationToken)
        {
            var versions = new List<RemoteVersion>();
            foreach (var uid in note.AllUids.Order())
            {
                var content = await Remote.GetAsync(note with { Uid = uid, OlderUids = [] }, cancellationToken);
                versions.Add(new RemoteVersion(uid, content, TextNormalizer.Hash(content.Text)));
            }
            return versions;
        }

        /// <summary>並んでいる版の内容をまとめたハッシュ。内容が 1 種類ならそのハッシュ</summary>
        private static string CombinedHash(IReadOnlyList<RemoteVersion> versions)
        {
            var hashes = versions.Select(v => v.Hash).Distinct().Order(StringComparer.Ordinal).ToList();
            return hashes.Count == 1 ? hashes[0] : TextNormalizer.Hash(string.Join("\n", hashes));
        }

        /// <summary>ファイルが、この同期で読んだときのままか (読んだあとに保存・削除されていないか)</summary>
        private bool IsUnchanged(string path, string hash)
        {
            if (Local.Read(path) is { } current)
            {
                return TextNormalizer.Hash(current.Text) == hash;
            }
            Local.EnsureRootExists();
            return false;
        }

        private string WriteConflictFile(string path, TextFileFormat format, string remoteText)
        {
            var baseName = FileNameGenerator.ConflictBaseName(path, engine._time.GetLocalNow());
            var extension = Path.GetExtension(path);
            if (dryRun)
            {
                var planned = FileNameGenerator.MakeUnique(baseName, extension, c => Local.Exists(c) || _plannedNames.Contains(c));
                _plannedNames.Add(planned);
                return planned;
            }
            var created = Local.CreateNew(baseName, extension, remoteText, format, _plannedNames);
            _plannedNames.Add(created);
            return created;
        }

        private SyncEntry NewEntry(RemoteNoteInfo note, string path, string hash, bool isReadOnly) => new()
        {
            NoteUuid = note.Uuid,
            RelativePath = path,
            ImapUid = note.Uid,
            UidValidity = note.UidValidity,
            BaseHash = hash,
            LocalHash = hash,
            RemoteHash = hash,
            IsReadOnly = isReadOnly,
            LastSyncedAt = engine._time.GetUtcNow(),
        };

        /// <param name="remoteHash">メモ (<paramref name="note"/> の Uid の版) のハッシュ。版が並んでいるときは null</param>
        private void Record(SyncEntry entry, RemoteNoteInfo note, string localHash, string? remoteHash)
        {
            entry.ImapUid = note.Uid;
            entry.UidValidity = note.UidValidity;
            entry.LocalHash = localHash;
            entry.RemoteHash = remoteHash;
            entry.LastSyncedAt = engine._time.GetUtcNow();
            Save(entry);
        }

        private void Save(SyncEntry entry)
        {
            if (!dryRun)
            {
                engine._state.Save(entry);
            }
        }

        /// <summary>ファイルの形で書けない文字があり、UTF-8 (BOM 付き) に変えて書いたら知らせる</summary>
        private void WarnIfEncodingChanged(string path, TextFileFormat format, string text, string? uuid, string? title)
        {
            if (!format.CanRepresent(text))
            {
                Add(SyncActionKind.EncodingChanged, path, uuid, title);
                engine._logger.LogWarning("{Encoding} で書けない文字があるので、UTF-8 (BOM 付き) で書きます: {Path} ({Uuid})",
                    format.Encoding.WebName, path, uuid);
            }
        }

        /// <summary>
        /// メモの内容をファイルに書かない同期でも、読み取り専用に変わっていれば知らせ、ファイルの属性を合わせる。
        /// 写真を足した・消しただけでは文が変わらず、ファイルに書く道を通らないため
        /// </summary>
        /// <returns>最後に読んだファイルの内容のハッシュ (<see cref="MarkReadOnly"/> と同じ)</returns>
        private string ApplyReadOnly(string path, NoteContent content, bool wasReadOnly, string localHash, string remoteHash)
        {
            var seenHash = localHash;
            if (!dryRun && !content.IsReadOnly && wasReadOnly)
            {
                SetReadOnly(path, false);
            }
            else if (!dryRun && content.IsReadOnly && localHash == remoteHash)
            {
                // 違う内容のときは、利用者がファイルを直せるように付けない
                seenHash = MarkReadOnly(path, localHash);
            }
            WarnIfReadOnly(path, content, wasReadOnly);
            return seenHash;
        }

        /// <summary>
        /// 読み取り専用のメモと同じ内容だったファイルに、読み取り専用の属性を付ける。
        /// この同期で読んだあとに利用者がファイルを保存していたら、直せるように付けない (同じ内容に戻ったら、次の同期で付ける)。
        /// ファイルが無くなっていたら、<see cref="SetReadOnly"/> が投げて次の同期に回す
        /// </summary>
        /// <param name="hash">この同期で読んだときの内容のハッシュ</param>
        /// <returns>今の内容のハッシュ。対応付けの LocalHash に残すと、同じ内容に戻ったことが次の同期で分かる</returns>
        private string MarkReadOnly(string path, string hash)
        {
            if (Local.Read(path) is { } current && TextNormalizer.Hash(current.Text) is var currentHash && currentHash != hash)
            {
                return currentHash;
            }
            SetReadOnly(path, true);
            return hash;
        }

        /// <summary>
        /// ファイルの読み取り専用の属性を変える。属性を変えられない場所でも、内容は同期できるので続ける。
        /// ファイルが無いときと、フォルダーごと見えなくなったときは投げて、次の同期に回す
        /// (続けると、ファイルを利用者が消したことになったり、属性を付けないまま済んだことになったりするため)
        /// </summary>
        private void SetReadOnly(string path, bool readOnly)
        {
            try
            {
                Local.SetReadOnly(path, readOnly);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException and not (FileNotFoundException or DirectoryNotFoundException) && Local.RootExists)
            {
                engine._logger.LogWarning(ex, "ファイルの読み取り専用の属性を変えられません。このまま同期を続けます: {Path}", path);
            }
        }

        /// <summary>読み取り専用のメモを新しく見つけたら知らせる (iPhone で編集されるたびには知らせない)</summary>
        private void WarnIfReadOnly(string path, NoteContent content, bool wasReadOnly = false)
        {
            if (content.IsReadOnly && !wasReadOnly)
            {
                Add(SyncActionKind.ReadOnlyDetected, path, content.Uuid, content.Title);
                engine._logger.LogWarning("画像などを含む読み取り専用のメモです。ファイルの変更はメモに反映しません: {Path} ({Uuid} {Title})", path, content.Uuid, content.Title);
            }
        }

        private void Add(SyncActionKind kind, string? path, string? uuid, string? title, string? detail = null)
        {
            Report.Actions.Add(new SyncAction(kind, path, uuid, title, detail));
            if (kind != SyncActionKind.Error)
            {
                engine._logger.LogInformation("{DryRun}{Kind}: {Path} ({Uuid} {Title}) {Detail}",
                    dryRun ? "[ドライラン] " : "", kind, path, uuid, title, detail);
            }
        }

        /// <summary>フォルダーにあるメモの版 1 つ</summary>
        private sealed record RemoteVersion(uint Uid, NoteContent Content, string Hash);

        /// <summary>1 件分の処理。失敗しても記録して次へ進む</summary>
        private async Task GuardAsync(string? path, string? uuid, string? title, Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (NoteStoreConnectionException)
            {
                // 接続が切れたら、その回の同期を打ち切る (呼び出し側で接続し直す)
                throw;
            }
            catch (Exception ex) when (ex is not OperationCanceledException && !Local.RootExists)
            {
                // 同期の途中でフォルダーが見えなくなった。ファイルごとの失敗にせず、この組の同期を打ち切る
                throw Local.RootMissing(ex);
            }
            catch (RemoteNoteChangedException ex)
            {
                Add(SyncActionKind.Deferred, path, uuid, title, ex.Message);
            }
            catch (IOException ex)
            {
                Add(SyncActionKind.Deferred, path, uuid, title, ex.Message);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Report.Actions.Add(new SyncAction(SyncActionKind.Error, path, uuid, title, ex.Message));
                engine._logger.LogError(ex, "同期に失敗しました: {Path} ({Uuid})", path, uuid);
            }
        }
    }
}
