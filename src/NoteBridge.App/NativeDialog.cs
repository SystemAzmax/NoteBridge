using System.Runtime.InteropServices;
using NoteBridge.App.Services;

namespace NoteBridge.App;

/// <summary>ウィンドウを持たないときに使う、Windows のメッセージボックス</summary>
internal static class NativeDialog
{
    private const uint MB_YESNO = 0x4;
    private const uint MB_ICONERROR = 0x10;
    private const uint MB_ICONQUESTION = 0x20;
    private const uint MB_ICONINFORMATION = 0x40;
    private const uint MB_SETFOREGROUND = 0x10000;
    private const int IDYES = 6;

    /// <summary>タイトルに出すアプリ名 (表示言語に合わせて日本語名と英語名を切り替える)</summary>
    private static string Caption => AppInfoProvider.GetProductName();

    public static void Info(string text) => MessageBox(0, text, Caption, MB_ICONINFORMATION | MB_SETFOREGROUND);

    public static void Error(string text) => MessageBox(0, text, Caption, MB_ICONERROR | MB_SETFOREGROUND);

    /// <summary>「はい」なら true</summary>
    public static bool Confirm(string text) =>
        MessageBox(0, text, Caption, MB_YESNO | MB_ICONQUESTION | MB_SETFOREGROUND) == IDYES;

    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(nint hWnd, string text, string caption, uint type);
}
