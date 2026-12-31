using System.Globalization;
using NoteBridge.App.Services;
using NoteBridge.Core.Local;
using NoteBridge.Core.Sync;

namespace NoteBridge.App.Tests.Services;

/// <summary>
/// <see cref="SyncStatusText"/> のテスト。
/// 同期が終わったあとに、トレイの状態に出す文を検証します。
/// </summary>
public class SyncStatusTextTests
{
    private static readonly FolderSyncState Ok = new(HasErrors: false, Failure: null, UnsupportedFiles: 0);

    /// <summary>
    /// 問題が無いとき、対応していない文字コードのファイルがあるとき、組やファイルを同期できなかったときの文を検証します。
    /// 同期できなかったときも、対応していない文字コードのファイルがあれば、件数を続けます。
    /// </summary>
    [Theory]
    [InlineData("ja-JP", "同期しました (10:00)", "同期しました (10:00)。文字コードに対応していないファイル 3 件は同期していません",
        "一部のファイルを同期できませんでした (10:00)", "同期できないフォルダーがあります (10:00)。見つかりません")]
    [InlineData("en-US", "Synced (10:00)", "Synced (10:00). 3 file(s) not synced (encoding)",
        "Some files could not be synced (10:00)", "Folder not synced (10:00). 見つかりません")]
    public void AfterSync_組の結果に合わせた文にする(string culture, string synced, string unsupported, string partial, string folderFailed)
    {
        // Arrange
        var original = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            var some = Ok with { UnsupportedFiles = 1 };
            var more = Ok with { UnsupportedFiles = 2 };
            var errors = Ok with { HasErrors = true };
            var failed = new FolderSyncState(HasErrors: true, Failure: "見つかりません", UnsupportedFiles: 0);

            // Act / Assert
            Assert.Equal((false, synced), Text(Ok, Ok));
            Assert.Equal((false, unsupported), Text(some, Ok, more));
            Assert.Equal((true, partial), Text(errors, Ok));
            Assert.Equal((true, folderFailed), Text(errors, failed, Ok));
            Assert.Equal((true, unsupported.Replace(synced, partial)), Text(errors, some, more));
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    /// <summary>
    /// ドライランのときと、初回の同期がまだの組があるときは、そのことが分かる文になることを検証します。
    /// </summary>
    [Fact]
    public void AfterSync_ドライランと_初回の同期がまだの組があるときは_文を変える()
    {
        // Act
        var messages = new[]
        {
            SyncStatusText.AfterSync([Ok], "10:00", dryRun: false, hasSkippedFolder: false).Message,
            SyncStatusText.AfterSync([Ok], "10:00", dryRun: true, hasSkippedFolder: false).Message,
            SyncStatusText.AfterSync([Ok], "10:00", dryRun: false, hasSkippedFolder: true).Message,
        };

        // Assert
        Assert.Equal(3, messages.Distinct().Count());
        Assert.All(messages, m => Assert.Contains("10:00", m));
    }

    /// <summary>
    /// 同期できないフォルダーと、対応していない文字コードのファイルの両方があるときに、件数がトレイのメニューで見え、
    /// 理由が最後までツールチップで見えることを検証します。長いパスは、後ろの方を残して短くします。
    /// </summary>
    [Theory]
    [InlineData("ja-JP", "メモブリッジ", "Z:\\存在しない\\Notes",
        "同期できないフォルダーがあります (10:00)。文字コードに対応していないファイル 123 件は同期していません。同期フォルダーがありません: Z:\\存在しない\\Notes")]
    [InlineData("ja-JP", "メモブリッジ", "Z:\\存在しない\\sample\\Documents\\Notes",
        "同期できないフォルダーがあります (10:00)。文字コードに対応していないファイル 123 件は同期していません。同期フォルダーがありません: …\\sample\\Documents\\Notes")]
    [InlineData("en-US", "NoteBridge", "Z:\\missing\\Notes",
        "Folder not synced (10:00). 123 file(s) not synced (encoding). Folder not found: Z:\\missing\\Notes")]
    [InlineData("en-US", "NoteBridge", "Z:\\missing\\sample\\Documents\\Notes\\",
        "Folder not synced (10:00). 123 file(s) not synced (encoding). Folder not found: …\\sample\\Documents\\Notes\\")]
    [InlineData("en-US", "NoteBridge", "Z:\\missing\\Notes from my iPhone and iPad",
        "Folder not synced (10:00). 123 file(s) not synced (encoding). Folder not found: …from my iPhone and iPad")]
    public void AfterSync_件数を先に出し_同期できない理由を続ける(string culture, string productName, string folder, string expected)
    {
        // Arrange
        var original = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            // 理由の文は、フォルダーが見つからないときに実際に出るものを使う
            var local = new LocalFolderStore(folder, [".txt"], TextFileFormat.ForNewFile("utf-8", "CRLF"), historyGenerations: 0);
            var failure = Assert.Throws<DirectoryNotFoundException>(local.EnsureRootExists);
            var report = new SyncReport(dryRun: false);
            report.Actions.Add(new SyncAction(SyncActionKind.Error, null, null, null, failure.Message));

            // Act
            var failed = FolderSyncState.From(report, failure, local.Root);
            var result = SyncStatusText.AfterSync([failed, Ok with { UnsupportedFiles = 123 }], "10:00", dryRun: false, hasSkippedFolder: true);

            // Assert
            Assert.Equal((true, expected), result);
            Assert.Contains("123", SyncStatusText.ForMenu(expected));
            Assert.Equal($"{productName} - {expected}", SyncStatusText.ForTooltip(productName, expected));
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    /// <summary>
    /// 件数が無ければ、上の名前が長いフォルダーでも、トレイのメニューに最後の名前まで出ることを検証します。
    /// </summary>
    [Theory]
    [InlineData("ja-JP", "同期できないフォルダーがあります (10:00)。同期フォルダーがありません: …ntoso Corporation\\Notes")]
    [InlineData("en-US", "Folder not synced (10:00). Folder not found: …ntoso Corporation\\Notes")]
    public void ForMenu_件数が無ければ_フォルダーの最後の名前まで出す(string culture, string expected)
    {
        // Arrange
        var original = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            var local = new LocalFolderStore("Z:\\sample\\OneDrive - Contoso Corporation\\Notes", [".txt"], TextFileFormat.ForNewFile("utf-8", "CRLF"), historyGenerations: 0);
            var failure = Assert.Throws<DirectoryNotFoundException>(local.EnsureRootExists);

            // Act
            var message = Text(FolderSyncState.From(new SyncReport(dryRun: false), failure, local.Root)).Message;

            // Assert
            Assert.Equal(expected, SyncStatusText.ForMenu(message));
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    /// <summary>
    /// メニューは 72 文字、ツールチップはアプリの名前を入れて 120 文字を超えたら、後ろを「…」にすることを検証します。
    /// </summary>
    [Fact]
    public void ForMenuとForTooltip_長い文は後ろを切る()
    {
        Assert.Equal(new string('a', 72), SyncStatusText.ForMenu(new string('a', 72)));
        Assert.Equal(new string('a', 72) + "…", SyncStatusText.ForMenu(new string('a', 73)));
        Assert.Equal("App - " + new string('a', 114), SyncStatusText.ForTooltip("App", new string('a', 114)));
        Assert.Equal("App - " + new string('a', 114) + "…", SyncStatusText.ForTooltip("App", new string('a', 115)));
    }

    /// <summary>
    /// 残せる長さより長い、つないだ絵文字で終わるパスでも、サロゲート ペアの半分を残さないことを検証します。
    /// </summary>
    [Fact]
    public void From_つないだ絵文字が長すぎるパスでも_文字の半分を残さない()
    {
        // Arrange
        var root = "C:\\" + string.Join('\u200D', Enumerable.Repeat("😄", 12)) + "\uFE0F";

        // Act
        var state = FolderSyncState.From(new SyncReport(dryRun: false), new IOException(root), root);

        // Assert
        Assert.Equal("…" + string.Concat(Enumerable.Repeat("\u200D😄", 7)) + "\uFE0F", state.Failure);
    }

    /// <summary>
    /// 理由の文にあるのが、組のフォルダーの中のファイルやフォルダーのパスのときも、フォルダーの部分だけを短くすることを検証します。
    /// </summary>
    [Theory]
    [InlineData("C:\\Notes\\", "'C:\\Notes\\sub'", "'C:\\Notes\\sub'")]
    [InlineData("C:\\Users\\sample\\Documents\\Notes", "'c:\\users\\sample\\documents\\notes\\sub'", "'…\\sample\\Documents\\Notes\\sub'")]
    [InlineData("C:\\Users\\sample\\Documents\\Notes", "ほかの理由", "ほかの理由")]
    // 上の名前が長くても、どの組か分かるだけ残す
    [InlineData("C:\\Users\\sample\\OneDrive - Contoso Corporation\\Notes", "C:\\Users\\sample\\OneDrive - Contoso Corporation\\Notes", "…ntoso Corporation\\Notes")]
    // 24 文字まではそのまま
    [InlineData("C:\\123456789012345678901", "C:\\123456789012345678901", "C:\\123456789012345678901")]
    [InlineData("C:\\1234567890123456789012", "C:\\1234567890123456789012", "…\\1234567890123456789012")]
    // 絵文字と、結合文字の付いた文字の途中では切らない
    [InlineData("C:\\😄😄😄😄😄😄😄😄😄😄😄😄😄😄😄", "C:\\😄😄😄😄😄😄😄😄😄😄😄😄😄😄😄", "…😄😄😄😄😄😄😄😄😄😄😄")]
    [InlineData("C:\\か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099", "C:\\か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099", "…か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099か\u3099")]
    public void From_理由の中のフォルダーのパスを短くする(string root, string failure, string expected)
    {
        // Act
        var state = FolderSyncState.From(new SyncReport(dryRun: false), new IOException(failure), root);

        // Assert
        Assert.Equal(expected, state.Failure);
    }

    /// <summary>
    /// 対応していない文字コードのファイルと、初回の同期がまだの組の両方があるときに、トレイのメニューでも件数が見えることを検証します。
    /// </summary>
    [Theory]
    [InlineData("ja-JP", "同期しました (10:00)。文字コードに対応していないファイル 12 件は同期していません。初回の同期がまだのフォルダーは同期していません")]
    [InlineData("en-US", "Synced (10:00). 12 file(s) not synced (encoding). Folders whose first sync is not done are not synced")]
    public void AfterSync_件数を先に出し_初回の同期がまだの組のことを続ける(string culture, string expected)
    {
        // Arrange
        var original = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            // Act
            var result = SyncStatusText.AfterSync([Ok with { UnsupportedFiles = 12 }], "10:00", dryRun: false, hasSkippedFolder: true);

            // Assert
            Assert.Equal((false, expected), result);
            Assert.Contains("12", SyncStatusText.ForMenu(expected));
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    private static (bool IsError, string Message) Text(params FolderSyncState[] folders) =>
        SyncStatusText.AfterSync(folders, "10:00", dryRun: false, hasSkippedFolder: false);
}
