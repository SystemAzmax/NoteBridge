using NoteBridge.App.Services;
using Windows.Graphics;

namespace NoteBridge.App.Tests.Services;

/// <summary>
/// <see cref="WindowSizeCalculator"/> のテスト。
/// 表示の拡大率と作業領域に合わせた、設定画面 (680 × 860) の大きさと位置を検証します。
/// </summary>
public class WindowSizeCalculatorTests
{
    private static readonly SizeInt32 SettingsSize = new(680, 860);

    /// <summary>
    /// 拡大率を掛けた大きさが作業領域に入るときは、位置を変えずに、その大きさにすることを検証します。
    /// </summary>
    /// <param name="scale">拡大率。</param>
    /// <param name="expectedWidth">期待する幅。</param>
    /// <param name="expectedHeight">期待する高さ。</param>
    [Theory]
    [InlineData(1.0, 680, 860)]
    [InlineData(1.25, 850, 1075)]
    [InlineData(1.5, 1020, 1290)]
    [InlineData(2.0, 1360, 1720)]
    [InlineData(0, 680, 860)]
    public void InitialBounds_作業領域に入るとき_拡大率を掛けた大きさにする(double scale, int expectedWidth, int expectedHeight)
    {
        // Act
        var bounds = WindowSizeCalculator.InitialBounds(
            SettingsSize, scale, new RectInt32(0, 0, 3840, 2112), new PointInt32(104, 78));

        // Assert
        Assert.Equal(new RectInt32(104, 78, expectedWidth, expectedHeight), bounds);
    }

    /// <summary>
    /// 作業領域より大きくなるときは、作業領域に収めることを検証します。
    /// </summary>
    /// <param name="scale">拡大率。</param>
    /// <param name="workWidth">作業領域の幅。</param>
    /// <param name="workHeight">作業領域の高さ。</param>
    /// <param name="expectedWidth">期待する幅。</param>
    [Theory]
    [InlineData(1.0, 1366, 720, 680)]
    [InlineData(1.5, 1920, 1008, 1020)]
    [InlineData(2.5, 1600, 1000, 1600)]
    public void InitialBounds_作業領域より大きいとき_作業領域に収める(double scale, int workWidth, int workHeight, int expectedWidth)
    {
        // Act
        var bounds = WindowSizeCalculator.InitialBounds(
            SettingsSize, scale, new RectInt32(0, 0, workWidth, workHeight), new PointInt32(0, 26));

        // Assert
        Assert.Equal(new RectInt32(0, 0, expectedWidth, workHeight), bounds);
    }

    /// <summary>
    /// 今の位置では下や右にはみ出すときに、作業領域に入る位置までずらすことを検証します。
    /// 作業領域の左上が原点でないモニターでも確かめます。
    /// </summary>
    [Fact]
    public void InitialBounds_はみ出す位置にあるとき_作業領域の中にずらす()
    {
        // Arrange
        var workArea = new RectInt32(-1920, 40, 1920, 1040);

        // Act
        var bottomRight = WindowSizeCalculator.InitialBounds(SettingsSize, 1.0, workArea, new PointInt32(-300, 900));
        var topLeft = WindowSizeCalculator.InitialBounds(SettingsSize, 1.0, workArea, new PointInt32(-2000, 0));

        // Assert
        Assert.Equal(new RectInt32(-680, 220, 680, 860), bottomRight);
        Assert.Equal(new RectInt32(-1920, 40, 680, 860), topLeft);
    }

    /// <summary>
    /// 最小の幅に拡大率を掛け、作業領域より広くしないことを検証します。
    /// </summary>
    /// <param name="scale">拡大率。</param>
    /// <param name="expected">期待する幅。</param>
    [Theory]
    [InlineData(1.0, 480)]
    [InlineData(1.25, 600)]
    [InlineData(3.0, 1366)]
    [InlineData(0, 480)]
    public void MinimumWidth_拡大率を掛け_作業領域より広くしない(double scale, int expected)
    {
        // Act
        var width = WindowSizeCalculator.MinimumWidth(480, scale, new RectInt32(0, 0, 1366, 720));

        // Assert
        Assert.Equal(expected, width);
    }
}
