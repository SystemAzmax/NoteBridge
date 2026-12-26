using NoteBridge.App.Resources;
using NoteBridge.Core;
using Windows.ApplicationModel;

namespace NoteBridge.App;

/// <summary>
/// Windows にサインインしたときに起動するかどうか (設定の StartWithWindows)。
/// Package.appxmanifest の StartupTask を使う (パッケージから HKCU の Run キーに書くと、パッケージ専用の場所に振り替えられて効かないため)
/// </summary>
internal static class StartupRegistration
{
    /// <summary>Package.appxmanifest の StartupTask の TaskId</summary>
    private const string TaskId = "NoteBridgeStartup";

    /// <summary>起動の登録を設定に合わせる</summary>
    /// <returns>起動するようにできなかった理由 (タスク マネージャーで無効にされているなど)。できたら null</returns>
    public static async Task<string?> ApplyAsync(bool enabled)
    {
        // パッケージなしのビルド (テストとスクリーンショットの作成用) には StartupTask が無いので、登録しない
        if (!AppPaths.IsPackaged)
        {
            return null;
        }

        var task = await StartupTask.GetAsync(TaskId);
        if (!enabled)
        {
            if (task.State == StartupTaskState.Enabled)
            {
                task.Disable();
            }
            return null;
        }
        var state = task.State == StartupTaskState.Enabled ? task.State : await task.RequestEnableAsync();
        return state switch
        {
            StartupTaskState.DisabledByUser => Strings.StartupDisabledByUser,
            StartupTaskState.DisabledByPolicy => Strings.StartupDisabledByPolicy,
            _ => null,
        };
    }
}
