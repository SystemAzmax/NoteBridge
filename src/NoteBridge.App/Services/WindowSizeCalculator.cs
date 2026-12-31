using Windows.Graphics;

namespace NoteBridge.App.Services;

/// <summary>
/// 表示の拡大率と、画面の作業領域 (タスクバーを除いた領域) に合わせて、ウィンドウの大きさと位置を計算する。
/// 渡す作業領域と位置、返す値は、どれも物理ピクセル。大きさは、拡大率 100% のときの値で渡す。
/// </summary>
public static class WindowSizeCalculator
{
    /// <summary>
    /// 開いたときの大きさと位置を計算する。拡大率を掛けた大きさが作業領域より大きければ、作業領域に収める。
    /// 位置は、作業領域からはみ出すときだけずらす。
    /// </summary>
    /// <param name="size">拡大率 100% のときの大きさ</param>
    /// <param name="scale">拡大率 (150% なら 1.5)。0 以下なら 1 とみなす</param>
    /// <param name="workArea">ウィンドウのあるモニターの作業領域</param>
    /// <param name="position">今の位置</param>
    public static RectInt32 InitialBounds(SizeInt32 size, double scale, RectInt32 workArea, PointInt32 position)
    {
        var width = Math.Min(Scale(size.Width, scale), workArea.Width);
        var height = Math.Min(Scale(size.Height, scale), workArea.Height);
        return new RectInt32(
            Math.Clamp(position.X, workArea.X, workArea.X + workArea.Width - width),
            Math.Clamp(position.Y, workArea.Y, workArea.Y + workArea.Height - height),
            width,
            height);
    }

    /// <summary>最小の幅を計算する。作業領域より広くはしない</summary>
    /// <param name="width">拡大率 100% のときの幅</param>
    /// <param name="scale">拡大率 (150% なら 1.5)。0 以下なら 1 とみなす</param>
    /// <param name="workArea">ウィンドウのあるモニターの作業領域</param>
    public static int MinimumWidth(int width, double scale, RectInt32 workArea) => Math.Min(Scale(width, scale), workArea.Width);

    private static int Scale(int value, double scale) => (int)Math.Ceiling(value * (scale > 0 ? scale : 1.0));
}
