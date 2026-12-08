using System.Runtime.Versioning;

namespace NoteBridge.Core.Sync;

/// <summary>
/// 同期を 1 つのプロセスだけで行うためのロック (開発指示書 7 章の多重起動防止)。
/// CLI の sync / watch とトレイアプリで同じ名前のものを使う。
/// Mutex は取ったスレッドでしか解放できず、非同期の処理と相性が悪いので、数 1 の名前付きセマフォを使う。
/// プロセスが落ちるとハンドルが閉じられ、セマフォも消えるので、ロックが残り続けることはない。
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SyncLock : IDisposable
{
    private const string Name = @"Local\NoteBridge.Sync";

    private readonly Semaphore _semaphore;
    private bool _released;

    private SyncLock(Semaphore semaphore) => _semaphore = semaphore;

    /// <summary>ロックを取る。ほかのプロセスが持っていれば null</summary>
    public static SyncLock? TryAcquire()
    {
        var semaphore = new Semaphore(initialCount: 1, maximumCount: 1, Name);
        if (semaphore.WaitOne(TimeSpan.Zero))
        {
            return new SyncLock(semaphore);
        }
        semaphore.Dispose();
        return null;
    }

    public void Dispose()
    {
        if (!_released)
        {
            _semaphore.Release();
            _released = true;
        }
        _semaphore.Dispose();
    }
}
