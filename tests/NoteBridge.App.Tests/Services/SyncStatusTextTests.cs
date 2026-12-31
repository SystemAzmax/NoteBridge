using System.Globalization;
using NoteBridge.App.Services;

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
        "Some files could not be synced (10:00)", "A folder could not be synced (10:00). 見つかりません")]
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
    /// 同期できないフォルダーと、対応していない文字コードのファイルの両方があるときに、件数がトレイのメニュー (60 文字まで) で見え、
    /// 理由がツールチップ (アプリの名前を入れて 120 文字まで) で見えることを検証します。
    /// </summary>
    [Theory]
    [InlineData("ja-JP", "メモブリッジ", "同期フォルダーがありません: Z:\\Notes",
        "同期できないフォルダーがあります (10:00)。文字コードに対応していないファイル 12 件は同期していません。同期フォルダーがありません: Z:\\Notes")]
    [InlineData("en-US", "NoteBridge", "Sync folder not found: Z:\\Notes",
        "A folder could not be synced (10:00). 12 file(s) not synced (encoding). Sync folder not found: Z:\\Notes")]
    public void AfterSync_件数を先に出し_同期できない理由を続ける(string culture, string productName, string failure, string expected)
    {
        // Arrange
        var original = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            // Act
            var result = SyncStatusText.AfterSync([new(HasErrors: true, failure, UnsupportedFiles: 5), Ok with { UnsupportedFiles = 7 }], "10:00", dryRun: false, hasSkippedFolder: true);

            // Assert
            Assert.Equal((true, expected), result);
            Assert.InRange(expected.LastIndexOf("12", StringComparison.Ordinal), 0, 50);
            Assert.InRange($"{productName} - {expected}".Length, 0, 120);
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    /// <summary>
    /// 対応していない文字コードのファイルと、初回の同期がまだの組の両方があるときに、トレイのメニュー (60 文字まで) でも件数が見えることを検証します。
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
            Assert.InRange(expected.LastIndexOf("12", StringComparison.Ordinal), 0, 50);
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    private static (bool IsError, string Message) Text(params FolderSyncState[] folders) =>
        SyncStatusText.AfterSync(folders, "10:00", dryRun: false, hasSkippedFolder: false);
}
