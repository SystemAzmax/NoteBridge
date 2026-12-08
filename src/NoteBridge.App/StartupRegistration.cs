using Microsoft.Win32;
using NoteBridge.App.Resources;
using NoteBridge.Core;
using Windows.ApplicationModel;

namespace NoteBridge.App;

/// <summary>
/// Windows にサインインしたときに起動するかどうか (設定の StartWithWindows)。
/// exe 版は HKCU の Run キーに登録する。
/// ストア版は Package.appxmanifest の StartupTask を使う (パッケージから HKCU に書くと、パッケージ専用の場所に振り替えられて効かないため)
/// </summary>
internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "NoteBridge";

    /// <summary>Package.appxmanifest の StartupTask の TaskId</summary>
    private const string TaskId = "NoteBridgeStartup";

    /// <summary>起動の登録を設定に合わせる</summary>
    /// <returns>起動するようにできなかった理由 (タスク マネージャーで無効にされているなど)。できたら null</returns>
    public static async Task<string?> ApplyAsync(bool enabled)
    {
        if (!AppPaths.IsPackaged)
        {
            ApplyRunKey(enabled);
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

    private static void ApplyRunKey(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled && Environment.ProcessPath is { } exe)
        {
            key.SetValue(ValueName, $"\"{exe}\"");
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
