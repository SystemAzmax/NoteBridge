using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using NoteBridge.Core.Credentials;
using NoteBridge.Core.Local;
using NoteBridge.Core.Notes;
using NoteBridge.Core.Resources;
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

/// <summary>
/// 同期に使うもの (ロック、状態 DB、IMAP の接続、同期エンジン) をまとめて用意する。CLI とトレイアプリで使う。
/// 持っている間は同期のロックを持ち続ける。
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SyncSession : IDisposable
{
    private readonly SyncLock _lock;
    private readonly SyncStateRepository _state;
    private readonly string _target;
    private readonly Func<string> _password;

    private SyncSession(NoteBridgeSettings settings, SyncLock syncLock, SyncStateRepository state, string target, bool isFirstSync,
        Func<string> password, ImapClientProvider provider, LocalFolderStore local, SyncEngine engine)
    {
        Settings = settings;
        _lock = syncLock;
        _state = state;
        _target = target;
        _password = password;
        IsFirstSync = isFirstSync;
        Provider = provider;
        Local = local;
        Engine = engine;
    }

    public NoteBridgeSettings Settings { get; }

    /// <summary>まだ一度も同期が成り立っていない (初回はドライランの結果を見せて確認を取る。開発指示書 7 章)</summary>
    public bool IsFirstSync { get; private set; }

    public ImapClientProvider Provider { get; }

    public LocalFolderStore Local { get; }

    public SyncEngine Engine { get; }

    /// <summary>同期に使うものを用意する</summary>
    /// <param name="stateDatabase">状態 DB の場所</param>
    /// <param name="resetIfTargetChanged">
    /// 状態 DB が別の同期対象のものなら、対応付けを消して初回の同期からやり直す (ファイルとメモには触れない)。
    /// false なら <see cref="SyncSessionError.TargetMismatch"/> で止める
    /// </param>
    /// <exception cref="SyncSessionException">同期を始められない</exception>
    public static SyncSession Open(NoteBridgeSettings settings, string stateDatabase, ILogger logger, bool resetIfTargetChanged = false)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var errors = settings.Validate();
        if (errors.Count > 0)
        {
            throw new SyncSessionException(SyncSessionError.InvalidSettings, string.Format(Strings.SessionInvalidSettings, string.Join("\n", errors)));
        }

        var syncLock = SyncLock.TryAcquire()
            ?? throw new SyncSessionException(SyncSessionError.Busy, Strings.SessionBusy);
        SyncStateRepository? state = null;
        ImapClientProvider? provider = null;
        try
        {
            state = new SyncStateRepository(stateDatabase);
            var target = settings.DescribeSyncTarget();
            var savedTarget = state.GetMeta(SyncStateRepository.SyncTargetKey);
            if (savedTarget is not null && savedTarget != target)
            {
                if (!resetIfTargetChanged)
                {
                    throw new SyncSessionException(SyncSessionError.TargetMismatch,
                        string.Format(Strings.SessionTargetMismatch, stateDatabase, savedTarget, target));
                }
                state.Clear();
                logger.LogWarning("同期対象が変わったので、状態 DB の対応付けを消しました: {Old} → {New}", savedTarget, target);
                savedTarget = null;
            }
            var isFirstSync = savedTarget is null && state.GetAll().Count == 0;

            var targetName = WindowsCredentialStore.ImapTargetName(settings.Imap);
            if (WindowsCredentialStore.Read(targetName) is null)
            {
                throw new SyncSessionException(SyncSessionError.PasswordMissing, string.Format(Strings.SessionPasswordMissing, settings.Imap.UserName));
            }
            string Password() => WindowsCredentialStore.Read(targetName)
                ?? throw new InvalidOperationException(Strings.SessionPasswordNotInCredentialManager);
            provider = new ImapClientProvider(settings.Imap, Password);
            var store = new ImapNoteStore(provider, settings.Imap.Folder, settings.Imap.UserName, logger);
            var local = new LocalFolderStore(settings.LocalFolder, settings.Extensions,
                TextFileFormat.ForNewFile(settings.NewFileEncoding, settings.NewFileNewLine), settings.HistoryGenerations);
            var engine = new SyncEngine(store, local, state, SyncOptions.From(settings), logger);
            return new SyncSession(settings, syncLock, state, target, isFirstSync, Password, provider, local, engine);
        }
        catch
        {
            provider?.Dispose();
            state?.Dispose();
            syncLock.Dispose();
            throw;
        }
    }

    /// <summary>同期が成り立ったので、状態 DB に同期対象を記録する</summary>
    public void MarkSynced()
    {
        if (IsFirstSync || _state.GetMeta(SyncStateRepository.SyncTargetKey) is null)
        {
            _state.SetMeta(SyncStateRepository.SyncTargetKey, _target);
            IsFirstSync = false;
        }
    }

    /// <summary>同期を続けるもの (保存の検知、定期同期、設定でオンなら IMAP IDLE) を作る</summary>
    public SyncService CreateService(bool dryRun, ILogger logger)
    {
        // IDLE は同期とは別の接続で待つ (IDLE の間はその接続でほかのコマンドを送れないため)
        var remoteWatcher = Settings.UseImapIdle
            ? new ImapIdleWatcher(ct => ImapConnection.ConnectAsync(Settings.Imap, _password(), ct), Settings.Imap.Folder, logger)
            : null;
        return new SyncService(Engine, Local, SyncServiceOptions.From(Settings, dryRun), Provider.Reset, logger, remoteWatcher);
    }

    public void Dispose()
    {
        Provider.Dispose();
        _state.Dispose();
        _lock.Dispose();
    }
}
