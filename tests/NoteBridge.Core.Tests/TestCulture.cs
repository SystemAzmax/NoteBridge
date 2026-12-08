using System.Globalization;
using System.Runtime.CompilerServices;

namespace NoteBridge.Core.Tests;

/// <summary>
/// テストは日本語の文言 (競合ファイルの名前など) で確かめるため、PC の表示言語によらず表示言語を日本語にする。
/// 英語の文言を確かめるテストは、<see cref="Use"/> でそのテストの中だけ切り替える。
/// </summary>
internal static class TestCulture
{
#pragma warning disable CA2255 // テストのアセンブリなので、読み込んだときに表示言語を決めてよい
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void UseJapaneseByDefault()
    {
        var japanese = CultureInfo.GetCultureInfo("ja-JP");
        CultureInfo.DefaultThreadCurrentUICulture = japanese;
        CultureInfo.CurrentUICulture = japanese;
    }

    /// <summary>破棄するまで、このテストの表示言語を切り替える (using で使う)</summary>
    public static IDisposable Use(string cultureName)
    {
        var original = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
        return new Restore(original);
    }

    private sealed class Restore(CultureInfo original) : IDisposable
    {
        public void Dispose() => CultureInfo.CurrentUICulture = original;
    }
}
