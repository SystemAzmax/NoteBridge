using System.Globalization;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using NoteBridge.App.Resources;
using NoteBridge.Core.Services;
using Windows.System.UserProfile;

namespace NoteBridge.App.Services;

/// <summary>
/// 起動したときに読んだ外観（テーマ）と表示の言語。
/// </summary>
/// <param name="Theme">テーマ。</param>
/// <param name="Language">表示の言語。Windows に合わせるときは <c>null</c>。</param>
internal sealed record StartupAppearance(AppTheme Theme, string? Language);

/// <summary>
/// 外観（テーマ）と表示の言語を、WinUI の画面に反映します。
/// </summary>
internal static class AppAppearanceApplier
{
    /// <summary>
    /// 保存した外観と表示の言語を読みます。
    /// アプリの起動の最初（ウィンドウを作る前）に、同期的に読むために使います。
    /// </summary>
    /// <param name="store">設定の保存先。</param>
    /// <returns>読んだ設定。読めない場合は、どちらも Windows に合わせる。</returns>
    public static StartupAppearance Load(IAppearanceSettingsStore store)
    {
        try
        {
            // UI のスレッドで待つと止まることがあるため、別のスレッドで読む
            return Task.Run(async () => new StartupAppearance(
                    await store.GetThemeAsync(),
                    await store.GetDisplayLanguageAsync()))
                .GetAwaiter()
                .GetResult();
        }
        catch (Exception ex)
        {
            LogError("外観と言語の設定の読み込み（起動時）", ex);
            return new StartupAppearance(AppTheme.System, null);
        }
    }

    /// <summary>
    /// 画面の文字の言語を決めて、App と Core の文字（どちらも resx）に指定します。
    /// App のコンストラクターで、ウィンドウを作る前に呼びます。
    /// </summary>
    /// <param name="language">
    /// 選んだ言語。Windows に合わせるときは <c>null</c>
    /// （日本語の Windows なら日本語、それ以外は英語）。
    /// </param>
    public static void ApplyLanguage(string? language)
    {
        var resourceLanguage = ResourceLanguage(language);
        // パッケージなし (Visual Studio からの exe 版の起動) では指定しない。
        // パッケージ ID が無いと、XAML のリソースの読み込みで例外 (0xC000027B) になって落ちる。
        // アプリの文字は resx で、言語は下の Strings.Culture で決めるため、指定しなくても画面の言語は変わる
        if (NoteBridge.Core.AppPaths.IsPackaged)
        {
            try
            {
                // WinAppSDK の Microsoft.Windows.Globalization ではなく、
                // Windows.Globalization のほうを毎回指定する（前の起動の値が残るため）
                Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride =
                    resourceLanguage;
            }
            catch (Exception ex)
            {
                // 指定できなくても、Windows の言語の設定で選ばれた言語で表示を続ける
                LogError("画面の言語の指定", ex);
            }
        }

        // Core の Strings.Culture と CurrentUICulture を指定し、App の Strings にも同じ言語を指定する
        // （非同期の処理の中でも同じ言語になるよう、Strings.Culture に指定する）
        Strings.Culture = AppLanguage.Apply(AppLanguage.FromLanguageTag(resourceLanguage));
    }

    /// <summary>
    /// 画面の文字に実際に使う言語を返します（Windows に合わせるときは、Windows の表示言語から決めます）。
    /// </summary>
    /// <param name="language">選んだ言語。Windows に合わせるときは <c>null</c>。</param>
    /// <returns>言語タグ（ja-JP か en-US）。</returns>
    public static string ResourceLanguage(string? language) =>
        AppAppearance.ResourceLanguage(language, GetWindowsCulture());

    /// <summary>
    /// テーマを、ウィンドウの中身とタイトルバーに反映します。
    /// </summary>
    /// <param name="window">ウィンドウ。</param>
    /// <param name="theme">テーマ。</param>
    public static void ApplyTheme(Window window, AppTheme theme)
    {
        if (window.Content is FrameworkElement root)
        {
            root.RequestedTheme = theme switch
            {
                AppTheme.Light => ElementTheme.Light,
                AppTheme.Dark => ElementTheme.Dark,
                _ => ElementTheme.Default,
            };
        }

        try
        {
            window.AppWindow.TitleBar.PreferredTheme = theme switch
            {
                AppTheme.Light => TitleBarTheme.Light,
                AppTheme.Dark => TitleBarTheme.Dark,
                _ => TitleBarTheme.UseDefaultAppMode,
            };
        }
        catch (Exception ex)
        {
            LogError("タイトルバーのテーマの指定", ex);
        }
    }

    /// <summary>
    /// ダイアログに使うテーマを返します。
    /// ContentDialog はウィンドウの中身のテーマを引き継がないため、
    /// 作るたびに <see cref="FrameworkElement.RequestedTheme"/> に指定します。
    /// </summary>
    /// <param name="xamlRoot">ダイアログを出すウィンドウの XamlRoot。</param>
    /// <returns>ウィンドウの中身の、今のテーマ。</returns>
    public static ElementTheme DialogTheme(XamlRoot? xamlRoot) =>
        (xamlRoot?.Content as FrameworkElement)?.ActualTheme
            ?? ElementTheme.Default;

    /// <summary>
    /// アプリを起動し直します。成功すると、この呼び出しからは戻りません。
    /// </summary>
    /// <returns>起動し直せなかった理由。</returns>
    public static string Restart() =>
        AppInstance.Restart(string.Empty).ToString();

    /// <summary>
    /// Windows の表示言語を返します。
    /// アプリで指定した言語の影響を受けないよう、利用者の言語の一覧の先頭を使います。
    /// </summary>
    /// <returns>Windows の表示言語。</returns>
    private static CultureInfo GetWindowsCulture()
    {
        try
        {
            var first = GlobalizationPreferences.Languages.FirstOrDefault();
            if (!string.IsNullOrEmpty(first))
            {
                return new CultureInfo(first);
            }
        }
        catch (Exception ex)
        {
            LogError("Windows の表示言語の取得", ex);
        }

        return CultureInfo.CurrentUICulture;
    }

    /// <summary>
    /// 失敗を記録します。
    /// </summary>
    /// <param name="operation">していたこと。</param>
    /// <param name="ex">例外。</param>
    private static void LogError(string operation, Exception ex) =>
        System.Diagnostics.Debug.WriteLine($"{operation}: {ex}");
}
