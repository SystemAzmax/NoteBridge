using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace NoteBridge.App.Services;

/// <summary>
/// ウィンドウの大きさを、今のモニターの拡大率と作業領域に合わせて決める。
/// AppWindow の大きさは物理ピクセルで、WinUI は拡大率に合わせて広げてくれないため。
/// </summary>
internal static class WindowSizer
{
    /// <summary>拡大率 100% のときの DPI</summary>
    private const double DefaultDpi = 96;

    /// <summary>開いたときの大きさにする (画面に出す前に呼ぶ)</summary>
    /// <param name="width">拡大率 100% のときの幅</param>
    /// <param name="height">拡大率 100% のときの高さ</param>
    public static void ApplyInitialSize(Window window, int width, int height)
    {
        var appWindow = window.AppWindow;
        appWindow.MoveAndResize(WindowSizeCalculator.InitialBounds(
            new SizeInt32(width, height), ScaleOf(window), WorkAreaOf(appWindow), appWindow.Position));
    }

    /// <summary>最小の幅を決める (拡大率の違うモニターに移したときにも呼ぶ)</summary>
    /// <param name="width">拡大率 100% のときの幅</param>
    public static void ApplyMinimumWidth(Window window, int width)
    {
        if (window.AppWindow.Presenter is not OverlappedPresenter presenter)
        {
            return;
        }
        var minimum = WindowSizeCalculator.MinimumWidth(width, ScaleOf(window), WorkAreaOf(window.AppWindow));
        if (presenter.PreferredMinimumWidth != minimum)
        {
            presenter.PreferredMinimumWidth = minimum;
        }
    }

    private static double ScaleOf(Window window) =>
        GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(window)) / DefaultDpi;

    private static RectInt32 WorkAreaOf(AppWindow window) =>
        DisplayArea.GetFromWindowId(window.Id, DisplayAreaFallback.Nearest).WorkArea;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);
}
