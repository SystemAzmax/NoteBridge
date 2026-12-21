using NoteBridge.Core.Services;

namespace NoteBridge.Core.Tests.Services;

/// <summary>
/// <see cref="AppearanceSettingsStore"/> と、設定の言語の値 (auto / ja / en) と言語タグの行き来のテスト。
/// </summary>
public class AppearanceSettingsStoreTests
{
    [Theory]
    [InlineData("ja", "ja-JP")]
    [InlineData(" EN ", "en-US")]
    [InlineData("auto", null)]
    [InlineData("fr", null)]
    [InlineData(null, null)]
    public void 設定の言語の値を_言語タグにする(string? language, string? expected)
    {
        AppLanguage.ToLanguageTag(language).Should().Be(expected);
    }

    [Theory]
    [InlineData("ja-JP", "ja")]
    [InlineData("en-us", "en")]
    [InlineData("fr-FR", "auto")]
    [InlineData(null, "auto")]
    public void 言語タグを_設定の言語の値にする(string? languageTag, string expected)
    {
        AppLanguage.FromLanguageTag(languageTag).Should().Be(expected);
    }

    [Fact]
    public async Task 設定ファイルが無ければ_どちらもWindowsに合わせる()
    {
        using var temp = new TempFolder();
        var store = new AppearanceSettingsStore(temp.File("settings.json"));

        (await store.GetThemeAsync()).Should().Be(AppTheme.System);
        (await store.GetDisplayLanguageAsync()).Should().BeNull();
    }

    [Fact]
    public async Task 保存したテーマと言語を読み戻せて_ほかの設定は変わらない()
    {
        using var temp = new TempFolder();
        var path = temp.File("settings.json");
        SettingsStore.Save(path, new NoteBridgeSettings { PollIntervalSeconds = 120 });
        var store = new AppearanceSettingsStore(path);

        await store.SaveThemeAsync(AppTheme.Dark);
        await store.SaveDisplayLanguageAsync(AppAppearance.ENGLISH);

        (await store.GetThemeAsync()).Should().Be(AppTheme.Dark);
        (await store.GetDisplayLanguageAsync()).Should().Be(AppAppearance.ENGLISH);
        var settings = SettingsStore.Load(path);
        settings.Theme.Should().Be("dark");
        settings.Language.Should().Be(AppLanguage.ENGLISH);
        settings.PollIntervalSeconds.Should().Be(120);
    }

    [Fact]
    public async Task Windowsに合わせるテーマは_空の文字で保存する()
    {
        using var temp = new TempFolder();
        var path = temp.File("settings.json");
        var store = new AppearanceSettingsStore(path);

        await store.SaveThemeAsync(AppTheme.Light);
        await store.SaveThemeAsync(AppTheme.System);

        SettingsStore.Load(path).Theme.Should().BeEmpty();
    }

    [Fact]
    public async Task 設定ファイルが壊れていると_例外を投げる()
    {
        // 起動時は AppAppearanceApplier.Load がこの例外を受け止め、どちらも Windows に合わせる
        using var temp = new TempFolder();
        var path = temp.File("settings.json");
        File.WriteAllText(path, "{ 壊れた");
        var store = new AppearanceSettingsStore(path);

        await FluentActions.Awaiting(store.GetThemeAsync).Should().ThrowAsync<System.Text.Json.JsonException>();
        await FluentActions.Awaiting(store.GetDisplayLanguageAsync).Should().ThrowAsync<System.Text.Json.JsonException>();
    }
}
