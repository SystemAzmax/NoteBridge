namespace NoteBridge.Core.Services;

/// <summary>
/// 外観 (テーマ) と表示の言語を、設定ファイル (settings.json) の Theme と Language に読み書きする。
/// どちらも、その PC だけの設定。
/// </summary>
/// <remarks>
/// 設定の画面は、ほかの項目と一緒に <see cref="SettingsStore.Save"/> で保存する。
/// ここで保存するのは、テーマか言語だけを変えるときに使う (ほかの項目は読んだ値のまま書き戻す)。
/// </remarks>
public sealed class AppearanceSettingsStore(string path) : IAppearanceSettingsStore
{
    /// <inheritdoc />
    public Task<AppTheme> GetThemeAsync() =>
        Task.FromResult(AppAppearance.ThemeFromSettingValue(Load()?.Theme));

    /// <inheritdoc />
    public Task SaveThemeAsync(AppTheme theme)
    {
        var settings = SettingsStore.Load(path);
        settings.Theme = AppAppearance.ThemeToSettingValue(theme) ?? "";
        SettingsStore.Save(path, settings);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<string?> GetDisplayLanguageAsync() =>
        Task.FromResult(AppLanguage.ToLanguageTag(Load()?.Language));

    /// <inheritdoc />
    public Task SaveDisplayLanguageAsync(string? language)
    {
        var settings = SettingsStore.Load(path);
        settings.Language = AppLanguage.FromLanguageTag(language);
        SettingsStore.Save(path, settings);
        return Task.CompletedTask;
    }

    /// <summary>設定を読む。ファイルが無い (初めての起動) ときは null で、どちらも Windows に合わせる</summary>
    private NoteBridgeSettings? Load() => File.Exists(path) ? SettingsStore.Load(path) : null;
}
