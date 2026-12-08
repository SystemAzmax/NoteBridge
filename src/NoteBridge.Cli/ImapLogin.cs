using MailKit.Net.Imap;
using MailKit.Security;
using NoteBridge.Core;
using NoteBridge.Core.Credentials;
using NoteBridge.Core.Notes;

namespace NoteBridge.Cli;

/// <summary>CLI から IMAP に接続する。アプリパスワードは資格情報マネージャーから読み、無ければ入力させる</summary>
internal static class ImapLogin
{
    /// <summary>接続先 (settings.json の Imap。--user があればアドレスをそれで置き換える)</summary>
    public static ImapSettings ResolveSettings(CommandArgs args)
    {
        var imap = SettingsStore.Load(AppPaths.SettingsFile).Imap;
        var user = args.Get("--user");
        if (!string.IsNullOrWhiteSpace(user))
        {
            imap.UserName = user.Trim();
        }
        if (string.IsNullOrWhiteSpace(imap.UserName))
        {
            throw new CommandLineException(
                $"Gmail のアドレスを --user で指定するか、{AppPaths.SettingsFile} の Imap.UserName に書いてください。");
        }
        return imap;
    }

    /// <summary>アプリパスワードが保存されていなければ、入力させて認証を確かめてから保存する</summary>
    public static async Task EnsurePasswordStoredAsync(ImapSettings imap, CancellationToken cancellationToken)
    {
        if (WindowsCredentialStore.Read(WindowsCredentialStore.ImapTargetName(imap)) is not null)
        {
            return;
        }
        using var client = await ConnectAsync(imap, cancellationToken);
        await client.DisconnectAsync(quit: true, cancellationToken);
    }

    /// <summary>
    /// 接続して認証する。パスワードが保存されていなければ入力させ、認証できたら保存する。
    /// </summary>
    public static async Task<ImapClient> ConnectAsync(ImapSettings imap, CancellationToken cancellationToken)
    {
        var targetName = WindowsCredentialStore.ImapTargetName(imap);
        var password = WindowsCredentialStore.Read(targetName);
        var isStored = password is not null;
        if (!isStored)
        {
            Console.WriteLine($"{imap.UserName} のアプリパスワードが保存されていません。");
            password = PasswordPrompt.Read("アプリパスワード (表示されません): ");
            if (password.Length == 0)
            {
                throw new CommandLineException("アプリパスワードが空です。");
            }
        }

        ImapClient client;
        try
        {
            client = await ImapConnection.ConnectAsync(imap, password!, cancellationToken);
        }
        catch (AuthenticationException)
        {
            throw new CommandLineException(isStored
                ? "保存してあるアプリパスワードで認証できませんでした。notebridge credential set で入れ直してください。"
                : "アプリパスワードで認証できませんでした。アドレスとアプリパスワードを確かめてください。");
        }

        if (!isStored)
        {
            WindowsCredentialStore.Write(targetName, imap.UserName, password!);
            Console.WriteLine($"アプリパスワードを資格情報マネージャーに保存しました ({targetName})。");
        }
        return client;
    }
}
