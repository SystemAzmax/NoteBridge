using NoteBridge.App.Services;

namespace NoteBridge.App.Tests.Services;

/// <summary>
/// <see cref="NotificationQueue"/> のテスト。
/// 通知を出す順番、同じ通知の扱い、長い本文の縮め方を検証します。
/// </summary>
public class NotificationQueueTests
{
    /// <summary>
    /// 急ぐ知らせ (エラー) が、待っているほかの通知より先に出て、同じ種類の中では足した順に出ることを検証します。
    /// </summary>
    [Fact]
    public void Take_エラーを先に_ほかは足した順に取り出す()
    {
        // Arrange
        var queue = new NotificationQueue();
        queue.Add("競合", "a", NotificationLevel.Warning);
        queue.Add("画像", "b", NotificationLevel.Info);
        queue.Add("認証", "c", NotificationLevel.Error);
        queue.Add("文字コード", "d", NotificationLevel.Warning);
        queue.Add("開始できない", "e", NotificationLevel.Error);

        // Act
        var titles = new List<string>();
        while (queue.Take() is { } next)
        {
            titles.Add(next.Title);
        }

        // Assert
        Assert.Equal(["認証", "開始できない", "競合", "画像", "文字コード"], titles);
        Assert.Null(queue.Take());
    }

    /// <summary>
    /// 同じ通知が待っていれば足さず、出したあとなら、また足すことを検証します。
    /// </summary>
    [Fact]
    public void Add_同じ通知が待っていれば足さない()
    {
        // Arrange
        var queue = new NotificationQueue();

        // Act
        queue.Add("競合", "a", NotificationLevel.Warning);
        queue.Add("競合", "a", NotificationLevel.Warning);
        queue.Add("競合", "b", NotificationLevel.Warning);

        // Assert
        Assert.Equal(["a", "b"], queue.Pending.Select(p => p.Message));
        queue.Take();
        queue.Add("競合", "a", NotificationLevel.Warning);
        Assert.Equal(["b", "a"], queue.Pending.Select(p => p.Message));
    }

    /// <summary>
    /// 長い本文を上限までに縮め、絵文字の途中では切らないことを検証します。
    /// </summary>
    [Fact]
    public void Add_長い本文は_絵文字の途中で切らずに縮める()
    {
        // Arrange
        const string family = "👨‍👩‍👧"; // つなげた絵文字 (8 文字分)
        var fits = new string('あ', NotificationQueue.MaxMessageLength);
        var queue = new NotificationQueue();

        // Act
        queue.Add("1", fits, NotificationLevel.Info);
        queue.Add("2", fits + "い", NotificationLevel.Info);
        queue.Add("3", new string('あ', 250) + family, NotificationLevel.Info);

        // Assert
        Assert.Equal(fits, queue.Pending[0].Message);
        Assert.Equal(new string('あ', 254) + "…", queue.Pending[1].Message);
        Assert.Equal(new string('あ', 250) + "…", queue.Pending[2].Message);
    }
}
