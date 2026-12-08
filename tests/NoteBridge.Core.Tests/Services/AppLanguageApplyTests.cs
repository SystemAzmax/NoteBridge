using System.Globalization;
using NoteBridge.Core.Local;
using NoteBridge.Core.Resources;
using NoteBridge.Core.Services;

namespace NoteBridge.Core.Tests.Services;

/// <summary>
/// 表示言語をアプリ全体で切り替えるテストは、ほかのテストの言語を変えてしまうため、ほかのテストと同時には動かさない。
/// </summary>
[CollectionDefinition(nameof(AppLanguageApplyCollection), DisableParallelization = true)]
public class AppLanguageApplyCollection;

/// <summary>
/// <see cref="AppLanguage.Apply"/> のテスト。
/// </summary>
[Collection(nameof(AppLanguageApplyCollection))]
public class AppLanguageApplyTests
{
    [Fact]
    public async Task 非同期の処理の中で切り替えても_抜けたあとも文字列とアプリ名はその言語のまま()
    {
        // 設定の保存は非同期の処理の中から呼ばれる。CultureInfo.CurrentUICulture はそこを抜けると元に戻るが、
        // 文字列とアプリ名は切り替えた言語のままでなければならない (トレイのメニューの一部だけが元の言語に戻らないように)
        using var _ = TestCulture.Use("ja-JP");
        try
        {
            await ApplyInAsyncMethod(AppLanguage.ENGLISH);

            CultureInfo.CurrentUICulture.Name.Should().Be("ja-JP");
            FileNameGenerator.Untitled.Should().Be("Untitled");
            AppDisplayName.GetCurrent().Should().Be(AppDisplayName.ENGLISH);
        }
        finally
        {
            Strings.Culture = null;
            TestCulture.UseJapaneseByDefault();
        }
    }

    private static async Task ApplyInAsyncMethod(string language)
    {
        AppLanguage.Apply(language);
        await Task.Yield();
    }
}
