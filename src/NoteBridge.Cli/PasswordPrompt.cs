using System.Text;

namespace NoteBridge.Cli;

/// <summary>パスワードを画面に表示せずに入力させる</summary>
internal static class PasswordPrompt
{
    public static string Read(string prompt)
    {
        if (Console.IsInputRedirected)
        {
            throw new CommandLineException("パスワードを入力できません。コンソールから実行してください。");
        }

        Console.Write(prompt);
        var buffer = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                break;
            }
            if (key.Key == ConsoleKey.Backspace)
            {
                if (buffer.Length > 0)
                {
                    buffer.Length--;
                }
                continue;
            }
            if (key.Key == ConsoleKey.Escape)
            {
                Console.WriteLine();
                throw new OperationCanceledException();
            }
            if (!char.IsControl(key.KeyChar))
            {
                buffer.Append(key.KeyChar);
            }
        }

        // Google のアプリパスワードは 4 文字ずつ空白で区切って表示されるので、空白を除いて使う
        var password = buffer.ToString().Replace(" ", "", StringComparison.Ordinal);
        buffer.Clear();
        return password;
    }
}
