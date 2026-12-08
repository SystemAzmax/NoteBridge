namespace NoteBridge.Core;

/// <summary>アプリが使うフォルダーとファイルの場所</summary>
public static class AppPaths
{
    /// <summary>設定・状態 DB・ログを置くフォルダー (%LOCALAPPDATA%\NoteBridge)</summary>
    public static string DataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NoteBridge");

    public static string SettingsFile => Path.Combine(DataFolder, "settings.json");

    public static string StateDatabase => Path.Combine(DataFolder, "state.db");

    public static string LogFolder => Path.Combine(DataFolder, "logs");

    /// <summary>同期フォルダーの中に作る作業用フォルダーの名前。同期の対象から外す</summary>
    public const string WorkFolderName = ".notebridge";

    /// <summary>リモートで消されたメモのファイルを移すフォルダー (同期フォルダーからの相対パス)</summary>
    public static string TrashFolderName { get; } = Path.Combine(WorkFolderName, "trash");

    /// <summary>上書きする前のファイルを残すフォルダー (同期フォルダーからの相対パス)</summary>
    public static string HistoryFolderName { get; } = Path.Combine(WorkFolderName, "history");
}
