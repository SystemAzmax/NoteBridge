using H.NotifyIcon;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;

namespace NoteBridge.App;

/// <summary>
/// トレイ常駐アプリ。起動してもウィンドウは開かず、トレイアイコンだけを出す。
/// 多重起動の防止 (Mutex)、同期エンジンの起動、設定画面、トースト通知はフェーズ 3 で足す。
/// </summary>
public partial class App : Application
{
    private TaskbarIcon? _trayIcon;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var exitCommand = (XamlUICommand)Resources["ExitApplicationCommand"];
        exitCommand.ExecuteRequested += OnExitRequested;

        _trayIcon = (TaskbarIcon)Resources["TrayIcon"];
        // ウィンドウを持たないアプリでは、XAML の木に載らないため明示的に作る
        _trayIcon.ForceCreate();
    }

    private void OnExitRequested(XamlUICommand sender, ExecuteRequestedEventArgs args)
    {
        _trayIcon?.Dispose();
        Exit();
    }
}
