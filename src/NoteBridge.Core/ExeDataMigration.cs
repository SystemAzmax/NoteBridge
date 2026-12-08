namespace NoteBridge.Core;

/// <summary>
/// ストア版をはじめて起動したときに、exe 版の設定と状態 DB を引き継ぐ (開発指示書 9 章のフェーズ 4)。
/// ストア版にまだ設定が無く、exe 版に設定があるときだけ、コピーする (exe 版のファイルは消さない)。
/// ログはコピーしない。アプリパスワードは資格情報マネージャーにあり、どちらの版からも読めるので、引き継ぎは要らない。
/// </summary>
public static class ExeDataMigration
{
    /// <summary>exe 版の設定と状態 DB を、ストア版のデータのフォルダーにコピーする</summary>
    /// <param name="exeDataFolder">exe 版のデータのフォルダー (<see cref="AppPaths.ExeDataFolder"/>)</param>
    /// <param name="dataFolder">ストア版のデータのフォルダー (<see cref="AppPaths.DataFolder"/>)</param>
    /// <returns>コピーしたファイル (データのフォルダーからの相対パス)。引き継がなかったら空</returns>
    public static IReadOnlyList<string> CopyIfNeeded(string exeDataFolder, string dataFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(exeDataFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataFolder);
        if (string.Equals(Path.GetFullPath(exeDataFolder), Path.GetFullPath(dataFolder), StringComparison.OrdinalIgnoreCase)
            || File.Exists(Path.Combine(dataFolder, AppPaths.SettingsFileName))
            || !File.Exists(Path.Combine(exeDataFolder, AppPaths.SettingsFileName)))
        {
            return [];
        }

        var names = new List<string> { AppPaths.SettingsFileName };
        // 古い形式の状態 DB と、組ごとの状態 DB (閉じたあとに残った WAL のファイルも一緒に)
        names.AddRange(WithWal(AppPaths.LegacyStateDatabaseName).Where(name => File.Exists(Path.Combine(exeDataFolder, name))));
        var exeState = Path.Combine(exeDataFolder, AppPaths.StateFolderName);
        if (Directory.Exists(exeState))
        {
            names.AddRange(Directory.EnumerateFiles(exeState)
                .Select(path => Path.Combine(AppPaths.StateFolderName, Path.GetFileName(path)))
                .Order(StringComparer.OrdinalIgnoreCase));
        }

        var copied = new List<string>();
        // 設定は最後にコピーする (途中で失敗したら、次に起動したときにもう一度引き継ぐ)
        foreach (var name in names.Skip(1).Append(names[0]))
        {
            var destination = Path.Combine(dataFolder, name);
            if (File.Exists(destination))
            {
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(Path.Combine(exeDataFolder, name), destination);
            copied.Add(name);
        }
        return copied;
    }

    private static IEnumerable<string> WithWal(string database) => [database, database + "-wal", database + "-shm"];
}
