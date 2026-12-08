using System.Diagnostics;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using Microsoft.Extensions.Logging;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NoteBridge.App.Services;
using NoteBridge.Core;
using NoteBridge.Core.Notes;
using NoteBridge.Core.Services;
using NoteBridge.Core.Sync;
using Serilog;
using Serilog.Extensions.Logging;
using Windows.UI;

namespace NoteBridge.App;

/// <summary>
/// トレイ常駐アプリ (開発指示書 9 章のフェーズ 3)。起動してもウィンドウは開かず、トレイアイコンだけを出す。
/// 同期は CLI と同じ Core の SyncSession / SyncService で行う。
/// </summary>
public partial class App : Application
{
    private const string InstanceMutexName = @"Local\NoteBridge.App";

    private Mutex? _instanceMutex;
    private SerilogLoggerFactory? _loggerFactory;
    private Microsoft.Extensions.Logging.ILogger _logger = null!;
    private DispatcherQueue _dispatcher = null!;
    private SyncController _controller = null!;
    private TaskbarIcon? _trayIcon;
    private MenuFlyoutItem _statusItem = null!;
    private MenuFlyoutItem _syncNowItem = null!;
    private MenuFlyoutItem _pauseItem = null!;
    private SettingsWindow? _settingsWindow;
    private bool _authErrorNotified;

    public App()
    {
        InitializeComponent();
        // ウィンドウ (設定画面など) を閉じても終わらない。終わるのはメニューの「終了」だけ
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // 多重起動の防止 (開発指示書 7 章)
        _instanceMutex = new Mutex(initiallyOwned: true, InstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            _instanceMutex.Dispose();
            _instanceMutex = null;
            NativeDialog.Info($"{AppDisplayName.JAPANESE}はすでに起動しています。タスクトレイのアイコンから操作してください。");
            Exit();
            return;
        }

        // ログには本文と認証情報を出さない (タイトルと UUID まで)
        Log.Logger = new LoggerConfiguration()
            .WriteTo.File(Path.Combine(AppPaths.LogFolder, "app-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14)
            .CreateLogger();
        _loggerFactory = new SerilogLoggerFactory(Log.Logger, dispose: true);
        _logger = _loggerFactory.CreateLogger("NoteBridge");
        UnhandledException += (_, e) => _logger.LogError(e.Exception, "処理されなかった例外");
        _logger.LogInformation("起動しました");

        _dispatcher = DispatcherQueue.GetForCurrentThread();
        CreateTrayIcon();

        _controller = new SyncController(_logger);
        _controller.StatusChanged += (status, message) => _dispatcher.TryEnqueue(() => ShowStatus(status, message));
        _controller.SyncCompleted += report => _dispatcher.TryEnqueue(() => NotifyReport(report));
        _controller.SyncFailed += ex => _dispatcher.TryEnqueue(() => NotifyFailure(ex));

        _ = StartSyncAsync(resetIfTargetChanged: false);
    }

    // ---- 同期 ----

    private async Task StartSyncAsync(bool resetIfTargetChanged)
    {
        try
        {
            await _controller.StartAsync(resetIfTargetChanged, ConfirmFirstSyncAsync);
        }
        catch (SyncSessionException ex) when (ex.Error is SyncSessionError.InvalidSettings or SyncSessionError.PasswordMissing)
        {
            _logger.LogWarning("設定が足りないので同期を始めません: {Message}", ex.Message);
            ShowStatus(SyncStatus.Stopped, "設定が必要です");
            OpenSettings("同期を始めるには、次の設定が必要です。\n" + ex.Message);
        }
        catch (SyncSessionException ex) when (ex.Error == SyncSessionError.TargetMismatch)
        {
            _logger.LogWarning("状態 DB が別の同期対象のものです: {Message}", ex.Message);
            if (NativeDialog.Confirm("設定の同期対象が、前回まで同期していたものと違います。\n\n" +
                                     "ファイルとメモの対応付けを消して、初回の同期からやり直しますか？ (ファイルとメモは消しません。同期する内容を確かめてから同期します)\n\n" +
                                     ex.Message))
            {
                await StartSyncAsync(resetIfTargetChanged: true);
            }
            else
            {
                ShowStatus(SyncStatus.Stopped, "同期対象が前回と違うため止めています");
            }
        }
        catch (SyncSessionException ex)
        {
            _logger.LogWarning("同期を始められません: {Message}", ex.Message);
            ShowStatus(SyncStatus.Error, ex.Message);
            Notify("同期を始められません", ex.Message, NotificationIcon.Error);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "同期を始められませんでした");
            ShowStatus(SyncStatus.Error, $"同期を始められませんでした: {ex.Message}");
            NotifyFailure(ex);
        }
    }

    private async Task<bool> ConfirmFirstSyncAsync(SyncReport plan)
    {
        var window = new FirstSyncWindow(plan);
        window.Activate();
        return await window.Result;
    }

    private async void OnSyncNow()
    {
        if (_controller.IsRunning)
        {
            _controller.SyncNow();
        }
        else
        {
            await StartSyncAsync(resetIfTargetChanged: false);
        }
    }

    private async void OnPauseOrResume()
    {
        if (_controller.Status == SyncStatus.Paused)
        {
            await _controller.ResumeAsync();
        }
        else
        {
            await _controller.PauseAsync();
        }
    }

    // ---- トレイアイコン ----

    private void CreateTrayIcon()
    {
        _statusItem = new MenuFlyoutItem { Text = AppInfoProvider.GetProductName(), IsEnabled = false };
        _syncNowItem = new MenuFlyoutItem { Text = "今すぐ同期", Command = new RelayCommand(OnSyncNow) };
        _pauseItem = new MenuFlyoutItem { Text = "一時停止", Command = new RelayCommand(OnPauseOrResume) };
        var menu = new MenuFlyout { AreOpenCloseAnimationsEnabled = false };
        menu.Items.Add(_statusItem);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(_syncNowItem);
        menu.Items.Add(_pauseItem);
        menu.Items.Add(new MenuFlyoutItem { Text = "同期フォルダーを開く", Command = new RelayCommand(OpenSyncFolder) });
        menu.Items.Add(new MenuFlyoutItem { Text = "設定...", Command = new RelayCommand(() => OpenSettings()) });
        menu.Items.Add(new MenuFlyoutItem { Text = "ログを開く", Command = new RelayCommand(OpenLogFolder) });
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(new MenuFlyoutItem { Text = "終了", Command = new RelayCommand(ExitApp) });

        _trayIcon = new TaskbarIcon
        {
            ToolTipText = AppInfoProvider.GetProductName(),
            ContextMenuMode = ContextMenuMode.PopupMenu,
            MenuActivation = PopupActivationMode.LeftOrRightClick,
            NoLeftClickDelay = true,
            ContextFlyout = menu,
            IconSource = StatusIcon(SyncStatus.Stopped),
        };
        // ウィンドウを持たないアプリでは、XAML の木に載らないため明示的に作る
        _trayIcon.ForceCreate();
    }

    private void ShowStatus(SyncStatus status, string message)
    {
        if (_trayIcon is null)
        {
            return;
        }
        _trayIcon.IconSource = StatusIcon(status);
        var tooltip = $"{AppInfoProvider.GetProductName()} - {message}";
        _trayIcon.ToolTipText = tooltip.Length > 120 ? tooltip[..120] + "…" : tooltip;
        _statusItem.Text = message.Length > 60 ? message[..60] + "…" : message;
        _pauseItem.Text = status == SyncStatus.Paused ? "再開" : "一時停止";
        _pauseItem.IsEnabled = _controller.IsRunning;
        _syncNowItem.IsEnabled = status != SyncStatus.Paused;
    }

    /// <summary>状態ごとのアイコン (同期済み: 青、同期中: 緑、エラー: 赤、一時停止・停止: 灰)</summary>
    private static GeneratedIconSource StatusIcon(SyncStatus status)
    {
        var (text, color) = status switch
        {
            SyncStatus.Synced => ("N", Color.FromArgb(255, 0x1B, 0x7F, 0xBF)),
            SyncStatus.Syncing => ("↻", Color.FromArgb(255, 0x2E, 0x9E, 0x5B)),
            SyncStatus.Error => ("!", Color.FromArgb(255, 0xC6, 0x28, 0x28)),
            SyncStatus.Paused => ("II", Color.FromArgb(255, 0x70, 0x70, 0x70)),
            _ => ("N", Color.FromArgb(255, 0x70, 0x70, 0x70)),
        };
        return new GeneratedIconSource
        {
            Text = text,
            Foreground = new SolidColorBrush(Colors.White),
            Background = new SolidColorBrush(color),
        };
    }

    // ---- 通知 (開発指示書 9 章: 競合、認証エラー、読み取り専用のメモ) ----

    private void NotifyReport(SyncReport report)
    {
        _authErrorNotified = false;
        var conflicts = report.Of(SyncActionKind.Conflict).ToList();
        if (conflicts.Count > 0)
        {
            Notify("競合しました",
                $"Windows と iPhone の両方で編集されました。iPhone の内容を競合ファイルに保存しました。\n{Names(conflicts, a => a.Detail)}",
                NotificationIcon.Warning);
        }
        var readOnly = report.Of(SyncActionKind.ReadOnlyDetected).ToList();
        if (readOnly.Count > 0)
        {
            Notify("読み取り専用のメモがあります",
                $"画像などを含むメモは、ファイルを変えてもメモに反映しません。\n{Names(readOnly, a => a.RelativePath)}",
                NotificationIcon.Info);
        }
    }

    private void NotifyFailure(Exception exception)
    {
        if (exception is NoteStoreConnectionException { IsAuthenticationFailure: true } && !_authErrorNotified)
        {
            _authErrorNotified = true;
            Notify("Gmail の認証に失敗しました", "設定でアプリパスワードを入れ直してください。", NotificationIcon.Error);
        }
    }

    private static string Names(List<SyncAction> actions, Func<SyncAction, string?> name)
    {
        var names = actions.Select(a => name(a) ?? a.Title ?? "").Take(3).ToList();
        return string.Join("\n", names) + (actions.Count > names.Count ? $"\nほか {actions.Count - names.Count} 件" : "");
    }

    private void Notify(string title, string message, NotificationIcon icon)
    {
        try
        {
            _trayIcon?.ShowNotification(title, message, icon);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "通知を出せませんでした: {Title}", title);
        }
    }

    // ---- メニュー ----

    private void OpenSettings(string? message = null)
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(_logger, message);
        _settingsWindow.Saved += async targetChanged => await StartSyncAsync(resetIfTargetChanged: targetChanged);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Activate();
    }

    private void OpenSyncFolder()
    {
        var folder = SettingsStore.Load(AppPaths.SettingsFile).LocalFolder;
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            OpenSettings("同期するフォルダーが設定されていないか、見つかりません。");
            return;
        }
        OpenInExplorer(folder);
    }

    private void OpenLogFolder()
    {
        Directory.CreateDirectory(AppPaths.LogFolder);
        OpenInExplorer(AppPaths.LogFolder);
    }

    private static void OpenInExplorer(string folder) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });

    private async void ExitApp()
    {
        _logger.LogInformation("終了します");
        await _controller.StopAsync();
        _settingsWindow?.Close();
        _trayIcon?.Dispose();
        _instanceMutex?.ReleaseMutex();
        _instanceMutex?.Dispose();
        _loggerFactory?.Dispose();
        Exit();
    }
}
