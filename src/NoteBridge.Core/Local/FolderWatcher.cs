namespace NoteBridge.Core.Local;

/// <summary>
/// 同期フォルダーの保存を検知する (開発指示書 6.2)。
/// - Changed / Created / Renamed / Deleted を見る。「一時ファイルに書いてから改名」する保存は、Renamed の新しい名前で扱う
/// - 同じファイルへのイベントは、最後のイベントからデバウンスの時間だけ待ってから 1 回にまとめて知らせる
/// - バッファーがあふれた (Error) ときは、フル照合を求める
/// </summary>
public sealed class FolderWatcher : IDisposable
{
    private readonly FileSystemWatcher _watcher;
    private readonly Func<string, bool> _isTarget;
    private readonly TimeSpan _debounce;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, ITimer> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();
    private bool _disposed;

    /// <param name="folder">監視するフォルダー (サブフォルダーは見ない)</param>
    /// <param name="isTarget">同期の対象にするファイル名か (拡張子・除外の規則)</param>
    /// <param name="time">デバウンスの時間を測る時計 (テストで差し替える)</param>
    public FolderWatcher(string folder, Func<string, bool> isTarget, TimeSpan debounce, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _isTarget = isTarget ?? throw new ArgumentNullException(nameof(isTarget));
        _debounce = debounce < TimeSpan.Zero ? TimeSpan.Zero : debounce;
        _watcher = new FileSystemWatcher(folder)
        {
            IncludeSubdirectories = false,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            InternalBufferSize = 64 * 1024,
        };
        _watcher.Changed += (_, e) => OnEvent(e.Name);
        _watcher.Created += (_, e) => OnEvent(e.Name);
        _watcher.Deleted += (_, e) => OnEvent(e.Name);
        _watcher.Renamed += (_, e) =>
        {
            // 改名前の名前 (消えたファイル) と改名後の名前 (保存されたファイル) の両方を知らせる
            OnEvent(e.OldName);
            OnEvent(e.Name);
        };
        _watcher.Error += (_, e) => OverflowDetected?.Invoke(e.GetException());
    }

    /// <summary>ファイルへのイベントが止んだ (引数はファイル名)</summary>
    public event Action<string>? FileSettled;

    /// <summary>イベントを取りこぼした可能性がある。フル照合が必要</summary>
    public event Action<Exception>? OverflowDetected;

    public void Start() => _watcher.EnableRaisingEvents = true;

    public void Stop() => _watcher.EnableRaisingEvents = false;

    private void OnEvent(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Contains(Path.DirectorySeparatorChar) || !_isTarget(name))
        {
            return;
        }
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            if (_pending.TryGetValue(name, out var timer))
            {
                timer.Change(_debounce, Timeout.InfiniteTimeSpan);
            }
            else
            {
                _pending[name] = _time.CreateTimer(Settle, name, _debounce, Timeout.InfiniteTimeSpan);
            }
        }
    }

    private void Settle(object? state)
    {
        var name = (string)state!;
        lock (_gate)
        {
            if (_disposed || !_pending.Remove(name, out var timer))
            {
                return;
            }
            timer.Dispose();
        }
        FileSettled?.Invoke(name);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            foreach (var timer in _pending.Values)
            {
                timer.Dispose();
            }
            _pending.Clear();
        }
        _watcher.Dispose();
    }
}
