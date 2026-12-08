using System.Net;
using MailKit.Net.Imap;
using MailKit.Security;
using NoteBridge.Core.Resources;

namespace NoteBridge.Core.Notes;

/// <summary>Gmail の IMAP に接続する</summary>
public static class ImapConnection
{
    /// <summary>接続と認証にかけてよい時間。過ぎたら <see cref="TimeoutException"/> にする (同期は待ってからやり直す)</summary>
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// 接続して、アプリパスワードで認証する。
    /// ProtocolLogger は付けない (AUTHENTICATE のやりとりにパスワードが含まれるため)。
    /// </summary>
    /// <param name="timeout">接続と認証にかけてよい時間。省くと <see cref="ConnectTimeout"/></param>
    /// <exception cref="TimeoutException">時間内に接続と認証が終わらなかった</exception>
    public static async Task<ImapClient> ConnectAsync(ImapSettings imap, string password, CancellationToken cancellationToken = default,
        TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(imap);
        ArgumentException.ThrowIfNullOrEmpty(imap.UserName);
        ArgumentException.ThrowIfNullOrEmpty(password);

        var client = new ImapClient();
        // 接続と認証が終わらないまま待ち続けないようにする (MailKit の既定の 2 分では、その間ずっと「同期しています」のままになる)
        var limit = timeout ?? ConnectTimeout;
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timer.CancelAfter(limit);
        try
        {
            await client.ConnectAsync(imap.Host, imap.Port, SecureSocketOptions.SslOnConnect, timer.Token);
            // アプリパスワードで認証する (OAuth2 には対応しない。開発指示書 9 章のフェーズ 4)
            client.AuthenticationMechanisms.Remove("XOAUTH2");
            client.AuthenticationMechanisms.Remove("OAUTHBEARER");
            await client.AuthenticateAsync(new NetworkCredential(imap.UserName, password), timer.Token);
            return client;
        }
        // MailKit は TLS のやりとりの途中で取り消されると SslHandshakeException に包んで投げるので、例外の型ではなくトークンで見分ける
        catch (Exception ex) when (ex is not OperationCanceledException && cancellationToken.IsCancellationRequested)
        {
            client.Dispose();
            throw new OperationCanceledException(ex.Message, ex, cancellationToken);
        }
        catch (Exception ex) when (timer.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            client.Dispose();
            throw new TimeoutException(string.Format(Strings.ImapConnectTimeout, imap.Host, limit.TotalSeconds), ex);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }
}
