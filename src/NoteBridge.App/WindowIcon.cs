using Microsoft.UI.Windowing;

namespace NoteBridge.App;

/// <summary>
/// ウィンドウのタイトルバーとタスクバーに、exe と同じアイコンを出す。
/// パッケージなしの WinUI 3 では、指定しないと既定のアイコンになる。
/// </summary>
internal static class WindowIcon
{
    private static readonly string IconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "NoteBridge.ico");

    public static void Apply(AppWindow window)
    {
        if (File.Exists(IconPath))
        {
            window.SetIcon(IconPath);
        }
    }
}
