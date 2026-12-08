using System.Text.Json;

namespace NoteBridge.Core;

/// <summary>設定ファイル (settings.json) を読む</summary>
public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>設定を読む。ファイルが無ければ既定値を返す。書いていない項目は既定値になる</summary>
    public static NoteBridgeSettings Load(string path)
    {
        if (!File.Exists(path))
        {
            return new NoteBridgeSettings();
        }

        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<NoteBridgeSettings>(stream, JsonOptions) ?? new NoteBridgeSettings();
    }
}
