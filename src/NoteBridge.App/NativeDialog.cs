using System.Runtime.InteropServices;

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

    public static void Info(string text) => MessageBox(0, text, "NoteBridge", MB_ICONINFORMATION | MB_SETFOREGROUND);

    public static void Error(string text) => MessageBox(0, text, "NoteBridge", MB_ICONERROR | MB_SETFOREGROUND);

    /// <summary>「はい」なら true</summary>
    public static bool Confirm(string text) =>
        MessageBox(0, text, "NoteBridge", MB_YESNO | MB_ICONQUESTION | MB_SETFOREGROUND) == IDYES;

    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(nint hWnd, string text, string caption, uint type);
}
