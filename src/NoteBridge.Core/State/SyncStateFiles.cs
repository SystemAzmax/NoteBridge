using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;

namespace NoteBridge.Core.State;

/// <summary>
/// 状態 DB のファイルの場所 (開発指示書 6.3)。同期するフォルダーの組ごとに、同期対象を表す文字列のハッシュを名前にした DB を置く。
/// 組のフォルダーを変えると別の DB になり、初回の同期からやり直す (前の組の DB は残し、同じ組に戻したらまた使う)。
/// </summary>
public static class SyncStateFiles
{
    /// <summary>組の状態 DB の場所</summary>
    /// <param name="target"><see cref="NoteBridgeSettings.DescribeSyncTarget"/> の値</param>
    public static string PathFor(string stateFolder, string target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(target)));
        return Path.Combine(stateFolder, hash[..16] + ".db");
    }

    /// <summary>
    /// 古い形式 (組が 1 つだけ) の状態 DB を、記録した同期対象の組の場所へ移す。
    /// 記録した同期対象がどの組とも違うとき、移す先にもう DB があるときは、何もしない (古い DB はそのまま残す)。
    /// </summary>
    /// <returns>移した先。移さなかったら null</returns>
    public static string? MigrateLegacy(string legacyDatabase, string stateFolder, IEnumerable<string> targets, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(logger);
        if (!File.Exists(legacyDatabase))
        {
            return null;
        }

        string? savedTarget;
        using (var legacy = new SyncStateRepository(legacyDatabase))
        {
            savedTarget = legacy.GetMeta(SyncStateRepository.SyncTargetKey);
        }
        if (savedTarget is null || !targets.Contains(savedTarget, StringComparer.Ordinal))
        {
            return null;
        }
        var destination = PathFor(stateFolder, savedTarget);
        if (File.Exists(destination))
        {
            return null;
        }

        Directory.CreateDirectory(stateFolder);
        // 閉じたあとに WAL のファイルが残っていれば、一緒に移す
        foreach (var suffix in new[] { "-wal", "-shm" })
        {
            if (File.Exists(legacyDatabase + suffix))
            {
                File.Move(legacyDatabase + suffix, destination + suffix);
            }
        }
        File.Move(legacyDatabase, destination);
        logger.LogInformation("古い形式の状態 DB を移しました: {Legacy} → {Destination}", legacyDatabase, destination);
        return destination;
    }
}
