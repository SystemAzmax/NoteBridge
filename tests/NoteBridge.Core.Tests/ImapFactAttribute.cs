namespace NoteBridge.Core.Tests;

/// <summary>
/// 実際の Gmail の IMAP に接続するテスト。環境変数 NOTEBRIDGE_TEST_IMAP が 1 のときだけ動かし、それ以外はスキップする
/// (ふだんの dotnet test で利用者のアカウントに触らないため)
/// </summary>
internal sealed class ImapFactAttribute : FactAttribute
{
    public const string EnvironmentVariable = "NOTEBRIDGE_TEST_IMAP";

    public ImapFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(EnvironmentVariable) != "1")
        {
            Skip = $"実際の Gmail に接続するテスト。動かすときは環境変数 {EnvironmentVariable}=1 を設定する";
        }
    }
}
