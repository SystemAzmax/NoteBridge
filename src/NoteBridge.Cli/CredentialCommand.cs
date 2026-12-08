using NoteBridge.Core.Credentials;

namespace NoteBridge.Cli;

/// <summary>資格情報マネージャーに保存するアプリパスワードの入れ直しと削除</summary>
internal static class CredentialCommand
{
    public const string Usage = """
          credential set [--user <アドレス>]
              アプリパスワードを入力させ、資格情報マネージャーに保存する (保存済みなら上書きする)
          credential remove [--user <アドレス>]
              保存したアプリパスワードを消す
        """;

    private static readonly string[] OptionNames = ["--user"];

    public static int Run(IReadOnlyList<string> rawArgs)
    {
        if (rawArgs.Count == 0)
        {
            throw new CommandLineException("credential の後に set か remove を指定してください。");
        }

        var args = CommandArgs.Parse(rawArgs.Skip(1), OptionNames, []);
        var imap = ImapLogin.ResolveSettings(args);
        var targetName = WindowsCredentialStore.ImapTargetName(imap);

        switch (rawArgs[0])
        {
            case "set":
                var password = PasswordPrompt.Read($"{imap.UserName} のアプリパスワード (表示されません): ");
                if (password.Length == 0)
                {
                    throw new CommandLineException("アプリパスワードが空です。");
                }
                WindowsCredentialStore.Write(targetName, imap.UserName, password);
                Console.WriteLine($"保存しました ({targetName})。");
                return 0;

            case "remove":
                Console.WriteLine(WindowsCredentialStore.Delete(targetName)
                    ? $"消しました ({targetName})。"
                    : $"保存されていません ({targetName})。");
                return 0;

            default:
                throw new CommandLineException($"credential の後に set か remove を指定してください: {rawArgs[0]}");
        }
    }
}
