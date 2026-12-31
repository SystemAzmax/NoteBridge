using System.Diagnostics;

namespace NoteBridge.Core.Tests;

/// <summary>テストごとの一時フォルダー。終わったら消す (読み取り専用の属性も外して消す)</summary>
internal sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "NoteBridge.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    /// <summary>ジャンクション (別のフォルダーを指すリンク) を作る。シンボリック リンクと違い、管理者の権限が要らない</summary>
    public static void CreateJunction(string link, string target)
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        process.WaitForExit();
        process.ExitCode.Should().Be(0, "ジャンクションを作る");
    }

    /// <summary>止めた直後の監視などがまだファイルを読んでいることがあるので、消せなければ少し待ってやり直す</summary>
    public void Dispose()
    {
        for (var retries = 30; ; retries--)
        {
            try
            {
                Delete();
                return;
            }
            catch (Exception ex) when (retries > 0 && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }

    private void Delete()
    {
        if (!Directory.Exists(Path))
        {
            return;
        }
        // ジャンクションの先は見ない (行き先が無いことも、ほかの所で片付けることもある)。消すときも、リンクだけが消える
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in Directory.EnumerateFiles(Path, "*", options))
        {
            System.IO.File.SetAttributes(file, FileAttributes.Normal);
        }
        Directory.Delete(Path, recursive: true);
    }
}
