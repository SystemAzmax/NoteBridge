using System.Runtime.Versioning;
using NoteBridge.Core.Credentials;

namespace NoteBridge.Core.Tests;

/// <summary>
/// 実際の資格情報マネージャーに、テスト用の名前で書いて読んで消す。
/// NoteBridge 本体が使う名前 (NoteBridge:imap:...) とは重ならない名前を使う。
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsCredentialStoreTests : IDisposable
{
    private readonly string _targetName = $"NoteBridge.Tests:{Guid.NewGuid():N}";

    public void Dispose() => WindowsCredentialStore.Delete(_targetName);

    [Fact]
    public void 保存していなければnullを返す()
    {
        WindowsCredentialStore.Read(_targetName).Should().BeNull();
        WindowsCredentialStore.Delete(_targetName).Should().BeFalse();
    }

    [Fact]
    public void 保存したパスワードを読み出せ_上書きと削除ができる()
    {
        WindowsCredentialStore.Write(_targetName, "someone@example.com", "abcd efgh 日本語 😀");
        WindowsCredentialStore.Read(_targetName).Should().Be("abcd efgh 日本語 😀");

        WindowsCredentialStore.Write(_targetName, "someone@example.com", "second");
        WindowsCredentialStore.Read(_targetName).Should().Be("second");

        WindowsCredentialStore.Delete(_targetName).Should().BeTrue();
        WindowsCredentialStore.Read(_targetName).Should().BeNull();
    }

    [Fact]
    public void ImapのターゲットはアドレスとホストでNoteBridgeの名前になる()
    {
        var imap = new ImapSettings { UserName = "someone@example.com" };

        WindowsCredentialStore.ImapTargetName(imap).Should().Be("NoteBridge:imap:someone@example.com@imap.gmail.com");
    }
}
