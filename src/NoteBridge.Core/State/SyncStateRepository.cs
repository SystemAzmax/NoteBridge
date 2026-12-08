using System.Globalization;
using Microsoft.Data.Sqlite;

namespace NoteBridge.Core.State;

/// <summary>
/// ファイルとメモの対応付けを SQLite (state.db) に保存する (開発指示書 6.3)。
/// 1 件ずつ保存するので、同期の途中で失敗しても保存済みのものは壊れない。
/// </summary>
public sealed class SyncStateRepository : IDisposable
{
    private readonly SqliteConnection _connection;

    public SyncStateRepository(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        var directory = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        if (directory is not null)
        {
            Directory.CreateDirectory(directory);
        }
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Pooling = false,
        }.ToString());
        _connection.Open();
        Execute("PRAGMA journal_mode = WAL;");
        Execute("""
            CREATE TABLE IF NOT EXISTS SyncEntries (
                NoteUuid           TEXT    NOT NULL PRIMARY KEY,
                RelativePath       TEXT    NOT NULL,
                ImapUid            INTEGER NULL,
                UidValidity        INTEGER NULL,
                BaseHash           TEXT    NULL,
                LocalHash          TEXT    NULL,
                RemoteHash         TEXT    NULL,
                LastSyncedAt       TEXT    NULL,
                IsDeleted          INTEGER NOT NULL DEFAULT 0,
                IsReadOnly         INTEGER NOT NULL DEFAULT 0,
                MissingCount       INTEGER NOT NULL DEFAULT 0,
                ConflictLocalHash  TEXT    NULL,
                ConflictRemoteHash TEXT    NULL,
                MultipleVersionsSince TEXT NULL
            );
            CREATE TABLE IF NOT EXISTS Meta (
                Key   TEXT NOT NULL PRIMARY KEY,
                Value TEXT NOT NULL
            );
            """);
        // フェーズ 2 の途中で足した列。前に作った state.db には無いので足す
        AddColumnIfMissing("SyncEntries", "MultipleVersionsSince", "TEXT NULL");
    }

    /// <summary>同期対象 (ローカルフォルダーと IMAP フォルダー) を記録するキー</summary>
    public const string SyncTargetKey = "SyncTarget";

    /// <summary>付随する情報を読む。無ければ null</summary>
    public string? GetMeta(string key)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT Value FROM Meta WHERE Key = $key;";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }

    /// <summary>付随する情報を保存する</summary>
    public void SetMeta(string key, string value)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "INSERT INTO Meta (Key, Value) VALUES ($key, $value) ON CONFLICT (Key) DO UPDATE SET Value = excluded.Value;";
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    /// <summary>すべての対応付け (削除済みを含む)</summary>
    public IReadOnlyList<SyncEntry> GetAll()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT * FROM SyncEntries ORDER BY RelativePath;";
        using var reader = command.ExecuteReader();
        var result = new List<SyncEntry>();
        while (reader.Read())
        {
            result.Add(new SyncEntry
            {
                NoteUuid = reader.GetString(reader.GetOrdinal("NoteUuid")),
                RelativePath = reader.GetString(reader.GetOrdinal("RelativePath")),
                ImapUid = GetUInt(reader, "ImapUid"),
                UidValidity = GetUInt(reader, "UidValidity"),
                BaseHash = GetString(reader, "BaseHash"),
                LocalHash = GetString(reader, "LocalHash"),
                RemoteHash = GetString(reader, "RemoteHash"),
                LastSyncedAt = GetDate(reader, "LastSyncedAt"),
                IsDeleted = reader.GetInt64(reader.GetOrdinal("IsDeleted")) != 0,
                IsReadOnly = reader.GetInt64(reader.GetOrdinal("IsReadOnly")) != 0,
                MissingCount = (int)reader.GetInt64(reader.GetOrdinal("MissingCount")),
                ConflictLocalHash = GetString(reader, "ConflictLocalHash"),
                ConflictRemoteHash = GetString(reader, "ConflictRemoteHash"),
                MultipleVersionsSince = GetDate(reader, "MultipleVersionsSince"),
            });
        }
        return result;
    }

    /// <summary>対応付けと付随する情報をすべて消す (同期対象を変えて、初回の同期からやり直すとき)</summary>
    public void Clear()
    {
        using var transaction = _connection.BeginTransaction();
        using var command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM SyncEntries; DELETE FROM Meta;";
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    /// <summary>対応付けを保存する (無ければ追加、あれば置き換え)</summary>
    public void Save(SyncEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        using var transaction = _connection.BeginTransaction();
        using var command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO SyncEntries (NoteUuid, RelativePath, ImapUid, UidValidity, BaseHash, LocalHash, RemoteHash,
                                     LastSyncedAt, IsDeleted, IsReadOnly, MissingCount, ConflictLocalHash, ConflictRemoteHash,
                                     MultipleVersionsSince)
            VALUES ($uuid, $path, $uid, $uidValidity, $base, $local, $remote,
                    $syncedAt, $deleted, $readOnly, $missing, $conflictLocal, $conflictRemote, $multipleSince)
            ON CONFLICT (NoteUuid) DO UPDATE SET
                RelativePath = excluded.RelativePath, ImapUid = excluded.ImapUid, UidValidity = excluded.UidValidity,
                BaseHash = excluded.BaseHash, LocalHash = excluded.LocalHash, RemoteHash = excluded.RemoteHash,
                LastSyncedAt = excluded.LastSyncedAt, IsDeleted = excluded.IsDeleted, IsReadOnly = excluded.IsReadOnly,
                MissingCount = excluded.MissingCount, ConflictLocalHash = excluded.ConflictLocalHash,
                ConflictRemoteHash = excluded.ConflictRemoteHash, MultipleVersionsSince = excluded.MultipleVersionsSince;
            """;
        command.Parameters.AddWithValue("$uuid", entry.NoteUuid);
        command.Parameters.AddWithValue("$path", entry.RelativePath);
        command.Parameters.AddWithValue("$uid", (object?)entry.ImapUid ?? DBNull.Value);
        command.Parameters.AddWithValue("$uidValidity", (object?)entry.UidValidity ?? DBNull.Value);
        command.Parameters.AddWithValue("$base", (object?)entry.BaseHash ?? DBNull.Value);
        command.Parameters.AddWithValue("$local", (object?)entry.LocalHash ?? DBNull.Value);
        command.Parameters.AddWithValue("$remote", (object?)entry.RemoteHash ?? DBNull.Value);
        command.Parameters.AddWithValue("$syncedAt", FormatDate(entry.LastSyncedAt));
        command.Parameters.AddWithValue("$deleted", entry.IsDeleted ? 1 : 0);
        command.Parameters.AddWithValue("$readOnly", entry.IsReadOnly ? 1 : 0);
        command.Parameters.AddWithValue("$missing", entry.MissingCount);
        command.Parameters.AddWithValue("$conflictLocal", (object?)entry.ConflictLocalHash ?? DBNull.Value);
        command.Parameters.AddWithValue("$conflictRemote", (object?)entry.ConflictRemoteHash ?? DBNull.Value);
        command.Parameters.AddWithValue("$multipleSince", FormatDate(entry.MultipleVersionsSince));
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    public void Dispose() => _connection.Dispose();

    private void Execute(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private void AddColumnIfMissing(string table, string column, string definition)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = $column;";
        command.Parameters.AddWithValue("$column", column);
        if ((long)command.ExecuteScalar()! == 0)
        {
            Execute($"ALTER TABLE {table} ADD COLUMN {column} {definition};");
        }
    }

    private static object FormatDate(DateTimeOffset? value) =>
        (object?)value?.ToString("O", CultureInfo.InvariantCulture) ?? DBNull.Value;

    private static DateTimeOffset? GetDate(SqliteDataReader reader, string column) =>
        GetString(reader, column) is { } value
            ? DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
            : null;

    private static string? GetString(SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    private static uint? GetUInt(SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : (uint)reader.GetInt64(ordinal);
    }
}
