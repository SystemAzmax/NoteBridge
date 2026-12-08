using System.Net;
using MailKit.Net.Imap;
using MailKit.Security;

namespace NoteBridge.Core.Notes;

/// <summary>Gmail の IMAP に接続する</summary>
public static class ImapConnection
{
    /// <summary>
    /// 接続して、アプリパスワードで認証する。
    /// ProtocolLogger は付けない (AUTHENTICATE のやりとりにパスワードが含まれるため)。
    /// </summary>
    public static async Task<ImapClient> ConnectAsync(ImapSettings imap, string password, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(imap);
        ArgumentException.ThrowIfNullOrEmpty(imap.UserName);
        ArgumentException.ThrowIfNullOrEmpty(password);

        var client = new ImapClient();
        try
        {
            await client.ConnectAsync(imap.Host, imap.Port, SecureSocketOptions.SslOnConnect, cancellationToken);
            // アプリパスワードで認証する (OAuth2 はフェーズ 4)
            client.AuthenticationMechanisms.Remove("XOAUTH2");
            client.AuthenticationMechanisms.Remove("OAUTHBEARER");
            await client.AuthenticateAsync(new NetworkCredential(imap.UserName, password), cancellationToken);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }
}
