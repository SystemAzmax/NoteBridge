using NoteBridge.Core.Services;

namespace NoteBridge.Core;

/// <summary>
/// アプリが使うフォルダーとファイルの場所。
/// ストア版 (パッケージあり) は、パッケージ専用のフォルダー (%LOCALAPPDATA%\Packages\&lt;ファミリー名&gt;\LocalState) に置く。
/// パッケージありのアプリが %LOCALAPPDATA% に書くと、パッケージ専用の別の場所に振り替えられ、
/// エクスプローラーで「ログを開く」と空に見えるため、はじめから振り替えの無い場所を使う (開発指示書 9 章のフェーズ 4)。
/// exe 版と CLI は %LOCALAPPDATA%\NoteBridge に置く。
/// </summary>
public static class AppPaths
{
    private static readonly string LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>ストア版のパッケージのファミリー名。exe 版と CLI では null</summary>
    public static string? PackageFamilyName { get; } = PackageIdentity.GetCurrentFamilyName();

    /// <summary>ストア版 (パッケージあり) として動いている</summary>
    public static bool IsPackaged => PackageFamilyName is not null;

    /// <summary>exe 版と CLI のデータのフォルダー (%LOCALAPPDATA%\NoteBridge)。ストア版は、はじめて起動したときにここから設定を引き継ぐ</summary>
    public static string ExeDataFolder { get; } = Path.Combine(LocalAppData, "NoteBridge");

    /// <summary>設定・状態 DB・ログを置くフォルダー (見本モードでは、見本のフォルダーの中)</summary>
    public static string DataFolder { get; } = SampleMode.DataFolder
        ?? (PackageFamilyName is { } family
            ? Path.Combine(LocalAppData, "Packages", family, "LocalState")
            : ExeDataFolder);

    public static string SettingsFile => Path.Combine(DataFolder, SettingsFileName);

    /// <summary>状態 DB を置くフォルダー。同期するフォルダーの組ごとに 1 つずつ DB を置く</summary>
    public static string StateFolder => Path.Combine(DataFolder, StateFolderName);

    /// <summary>古い形式 (同期するフォルダーが 1 組だけ) の状態 DB。同期を始めるときに <see cref="StateFolder"/> へ移す</summary>
    public static string LegacyStateDatabase => Path.Combine(DataFolder, LegacyStateDatabaseName);

    public static string LogFolder => Path.Combine(DataFolder, "logs");

    internal const string SettingsFileName = "settings.json";

    internal const string StateFolderName = "state";

    internal const string LegacyStateDatabaseName = "state.db";

    /// <summary>同期フォルダーの中に作る作業用フォルダーの名前。同期の対象から外す</summary>
    public const string WorkFolderName = ".notebridge";

    /// <summary>リモートで消されたメモのファイルを移すフォルダー (同期フォルダーからの相対パス)</summary>
    public static string TrashFolderName { get; } = Path.Combine(WorkFolderName, "trash");

    /// <summary>上書きする前のファイルを残すフォルダー (同期フォルダーからの相対パス)</summary>
    public static string HistoryFolderName { get; } = Path.Combine(WorkFolderName, "history");
}
