using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using NoteBridge.Core.Credentials;
using NoteBridge.Core.Local;
using NoteBridge.Core.Notes;
using NoteBridge.Core.Resources;
using NoteBridge.Core.Services;
using NoteBridge.Core.State;

namespace NoteBridge.Core.Sync;

/// <summary>同期を始められなかった理由</summary>
public enum SyncSessionError
{
    /// <summary>設定に足りないところがある</summary>
    InvalidSettings,

    /// <summary>ほかの NoteBridge (CLI かトレイアプリ) が同期している</summary>
    Busy,

    /// <summary>状態 DB が別の同期対象のもの</summary>
    TargetMismatch,

    /// <summary>アプリパスワードが資格情報マネージャーに無い</summary>
    PasswordMissing,
}

/// <summary>同期を始められない</summary>
public sealed class SyncSessionException(SyncSessionError error, string message) : Exception(message)
{
    public SyncSessionError Error { get; } = error;
}

/// <summary>同期するフォルダーの組 1 つに使うもの (状態 DB、ローカルのフォルダー、同期エンジン)</summary>
public sealed class SyncFolderSession : IDisposable
{
    private readonly SyncStateRepository _state;
    private readonly string _target;

    internal SyncFolderSession(SyncFolderSettings folder, string target, SyncStateRepository state, bool isFirstSync, LocalFolderStore local, SyncEngine engine)
    {
        Folder = folder;
        _target = target;
        _state = state;
        IsFirstSync = isFirstSync;
        Local = local;
        Engine = engine;
    }

    public SyncFolderSettings Folder { get; }

    /// <summary>ログと画面に出す名前 (ローカルのフォルダー ⇔ メモのフォルダー)</summary>
    public string Name => $"{Folder.LocalFolder} ⇔ {Folder.ImapFolder}";

    /// <summary>まだ一度も同期が成り立っていない (初回はドライランの結果を見せて確認を取る。開発指示書 7 章)</summary>
    public bool IsFirstSync { get; private set; }

    public LocalFolderStore Local { get; }

    public SyncEngine Engine { get; }

    /// <summary>同期が成り立ったので、状態 DB に同期対象を記録する</summary>
    public void MarkSynced()
    {
        if (IsFirstSync || _state.GetMeta(SyncStateRepository.SyncTargetKey) is null)
        {
            _state.SetMeta(SyncStateRepository.SyncTargetKey, _target);
            IsFirstSync = false;
        }
    }

    public void Dispose() => _state.Dispose();
}

/// <summary>
/// 同期に使うもの (ロック、IMAP の接続、組ごとの状態 DB と同期エンジン) をまとめて用意する。CLI とトレイアプリで使う。
/// 持っている間は同期のロックを持ち続ける。組はすべて同じ IMAP の接続で同期する。
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SyncSession : IDisposable
{
    private readonly SyncLock _lock;
    private readonly Func<string> _password;

    private SyncSession(NoteBridgeSettings settings, SyncLock syncLock, Func<string> password, ImapClientProvider provider, IReadOnlyList<SyncFolderSession> folders)
    {
        Settings = settings;
        _lock = syncLock;
        _password = password;
        Provider = provider;
        Folders = folders;
    }

    public NoteBridgeSettings Settings { get; }

    public ImapClientProvider Provider { get; }

    /// <summary>同期するフォルダーの組 (設定の順)</summary>
    public IReadOnlyList<SyncFolderSession> Folders { get; }

    /// <summary>初回の同期がまだの組がある</summary>
    public bool IsFirstSync => Folders.Any(f => f.IsFirstSync);

    /// <summary>同期に使うものを用意する</summary>
    /// <param name="stateFolder">状態 DB を置くフォルダー (組ごとに 1 つずつ DB を置く)</param>
    /// <param name="legacyStateDatabase">古い形式 (組が 1 つだけ) の状態 DB。あれば、同じ同期対象の組の場所へ移す</param>
    /// <exception cref="SyncSessionException">同期を始められない</exception>
    public static SyncSession Open(NoteBridgeSettings settings, string stateFolder, ILogger logger, string? legacyStateDatabase = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        // ローカルのフォルダーが見つからない組は、その組だけのエラーにする (SyncService。ほかの組は同期し、見えるようになったら同期する)
        var errors = settings.Validate(requireLocalFolders: false);
        if (errors.Count > 0)
        {
            throw new SyncSessionException(SyncSessionError.InvalidSettings, string.Format(Strings.SessionInvalidSettings, string.Join("\n", errors)));
        }

        var syncLock = SyncLock.TryAcquire()
            ?? throw new SyncSessionException(SyncSessionError.Busy, Strings.SessionBusy);
        var folders = new List<SyncFolderSession>();
        ImapClientProvider? provider = null;
        try
        {
            var targets = settings.Folders.Select(settings.DescribeSyncTarget).ToList();
            if (legacyStateDatabase is not null)
            {
                SyncStateFiles.MigrateLegacy(legacyStateDatabase, stateFolder, targets, logger);
            }

            Func<string> password;
            if (SampleMode.IsEnabled)
            {
                // 見本モードは Gmail に接続しないので、アプリパスワードは要らない
                password = () => "";
            }
            else
            {
                var targetName = WindowsCredentialStore.ImapTargetName(settings.Imap);
                if (WindowsCredentialStore.Read(targetName) is null)
                {
                    throw new SyncSessionException(SyncSessionError.PasswordMissing, string.Format(Strings.SessionPasswordMissing, settings.Imap.UserName));
                }
                password = () => WindowsCredentialStore.Read(targetName)
                    ?? throw new InvalidOperationException(Strings.SessionPasswordNotInCredentialManager);
            }
            provider = new ImapClientProvider(settings.Imap, password);

            for (var i = 0; i < settings.Folders.Count; i++)
            {
                folders.Add(OpenFolder(settings, settings.Folders[i], targets[i], stateFolder, provider, logger));
            }
            return new SyncSession(settings, syncLock, password, provider, folders);
        }
        catch
        {
            provider?.Dispose();
            foreach (var folder in folders)
            {
                folder.Dispose();
            }
            syncLock.Dispose();
            throw;
        }
    }

    private static SyncFolderSession OpenFolder(NoteBridgeSettings settings, SyncFolderSettings folder, string target, string stateFolder,
        ImapClientProvider provider, ILogger logger)
    {
        var stateDatabase = SyncStateFiles.PathFor(stateFolder, target);
        var state = new SyncStateRepository(stateDatabase);
        try
        {
            // 状態 DB の名前は同期対象から決めるので、違う対象の記録があるのは、名前が偶然重なったときだけ
            var savedTarget = state.GetMeta(SyncStateRepository.SyncTargetKey);
            if (savedTarget is not null && savedTarget != target)
            {
                throw new SyncSessionException(SyncSessionError.TargetMismatch,
                    string.Format(Strings.SessionTargetMismatch, stateDatabase, savedTarget, target));
            }
            var isFirstSync = savedTarget is null && state.GetAll().Count == 0;

            var store = SampleMode.IsEnabled
                ? SampleMode.CreateStore(folder.ImapFolder.Trim())
                : new ImapNoteStore(provider, folder.ImapFolder.Trim(), settings.Imap.UserName, logger);
            var local = new LocalFolderStore(folder.LocalFolder, settings.Extensions,
                TextFileFormat.ForNewFile(settings.NewFileEncoding, settings.NewFileNewLine), settings.HistoryGenerations,
                selectedFiles: folder.SelectedFiles);
            var engine = new SyncEngine(store, local, state, SyncOptions.From(settings), logger);
            return new SyncFolderSession(folder, target, state, isFirstSync, local, engine);
        }
        catch
        {
            state.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 同期を続けるもの (保存の検知、定期同期、設定でオンなら組ごとの IMAP IDLE) を作る。
    /// 同期が成り立った組は、状態 DB に同期対象を記録する
    /// </summary>
    /// <param name="folders">同期を続ける組。null ならすべての組 (初回の同期を取りやめた組を外すときに指定する)</param>
    public SyncService CreateService(bool dryRun, ILogger logger, IEnumerable<SyncFolderSession>? folders = null)
    {
        var serviceFolders = new List<SyncServiceFolder>();
        var sessions = new Dictionary<SyncServiceFolder, SyncFolderSession>();
        foreach (var folder in folders ?? Folders)
        {
            // IDLE は同期とは別の接続で待つ (IDLE の間はその接続でほかのコマンドを送れないため)
            // 見本モードは Gmail に接続しないので、IDLE も使わない
            var remoteWatcher = Settings.UseImapIdle && !SampleMode.IsEnabled
                ? new ImapIdleWatcher(ct => ImapConnection.ConnectAsync(Settings.Imap, _password(), ct), folder.Folder.ImapFolder.Trim(), logger)
                : null;
            var serviceFolder = new SyncServiceFolder(folder.Name, folder.Engine, folder.Local, remoteWatcher);
            serviceFolders.Add(serviceFolder);
            sessions.Add(serviceFolder, folder);
        }
        var service = new SyncService(serviceFolders, SyncServiceOptions.From(Settings, dryRun), Provider.Reset, logger);
        service.FolderSynced += result =>
        {
            if (!result.Report.DryRun && result.Failure is null)
            {
                sessions[result.Folder].MarkSynced();
            }
        };
        return service;
    }

    public void Dispose()
    {
        Provider.Dispose();
        foreach (var folder in Folders)
        {
            folder.Dispose();
        }
        _lock.Dispose();
    }
}
