using System.Text.Json;

namespace NoteBridge.Core;

/// <summary>設定ファイル (settings.json) を読み書きする</summary>
public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// 設定を読む。ファイルが無ければ既定値を返す。書いていない項目は既定値になる。
    /// 古い形式 (同期するフォルダーが 1 組だけの LocalFolder と Imap.Folder) は、Folders の 1 組目に移す
    /// </summary>
    public static NoteBridgeSettings Load(string path)
    {
        if (!File.Exists(path))
        {
            return new NoteBridgeSettings();
        }

        NoteBridgeSettings settings;
        using (var stream = File.OpenRead(path))
        {
            settings = JsonSerializer.Deserialize<NoteBridgeSettings>(stream, JsonOptions) ?? new NoteBridgeSettings();
        }
        settings.ReplaceUnusableValues();
        settings.MigrateLegacyFolder();
        return settings;
    }

    /// <summary>
    /// 読めなかった設定ファイルを、上書きする前に別の名前 (settings.broken-日時.json) で残す。残したファイルのパスを返す (ファイルが無ければ null)
    /// </summary>
    public static string? KeepBroken(string path, TimeProvider? time = null)
    {
        if (!File.Exists(path))
        {
            return null;
        }
        var stamp = (time ?? TimeProvider.System).GetLocalNow().ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var kept = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $"{Path.GetFileNameWithoutExtension(path)}.broken-{stamp}{Path.GetExtension(path)}");
        File.Copy(path, kept, overwrite: true);
        return kept;
    }

    /// <summary>設定を書く。書きかけのファイルが残らないよう、一時ファイルに書いてから置き換える</summary>
    public static void Save(string path, NoteBridgeSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (directory is not null)
        {
            Directory.CreateDirectory(directory);
        }
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(temp, path, overwrite: true);
    }
}
