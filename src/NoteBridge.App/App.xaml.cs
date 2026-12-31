using System.Diagnostics;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using Microsoft.Extensions.Logging;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NoteBridge.App.Resources;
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

    /// <summary>続けて通知を出す間隔。すぐに次を出すと、前の通知が表示されずに消える</summary>
    private static readonly TimeSpan NotificationInterval = TimeSpan.FromSeconds(7);

    private Mutex? _instanceMutex;
    private SerilogLoggerFactory? _loggerFactory;
    private Microsoft.Extensions.Logging.ILogger _logger = null!;
    private DispatcherQueue _dispatcher = null!;
    private SyncController _controller = null!;
    private TaskbarIcon? _trayIcon;
    private MenuFlyoutItem _statusItem = null!;
    private MenuFlyoutItem _syncNowItem = null!;
    private MenuFlyoutItem _pauseItem = null!;
    private MenuFlyout _menu = null!;
    private MenuFlyoutItem _syncFolderItem = null!;
    private MenuFlyoutSubItem _syncFoldersItem = null!;
    private MenuFlyoutItem _settingsItem = null!;
    private MenuFlyoutItem _logItem = null!;
    private MenuFlyoutItem _exitItem = null!;
    private SettingsWindow? _settingsWindow;
    private FirstSyncWindow? _firstSyncWindow;

    /// <summary>Windows の色の設定。テーマが「Windows の設定に合わせる」のとき、トレイのメニューを Windows のモードの変更に追従させる</summary>
    private readonly Windows.UI.ViewManagement.UISettings _uiSettings = new();
    private bool _authErrorNotified;
    private bool _exiting;

    /// <summary>まだ出していない通知。<see cref="NotificationInterval"/> ごとに 1 つずつ出す</summary>
    private readonly NotificationQueue _notifications = new();
    private DispatcherQueueTimer? _notificationTimer;

    /// <summary>起動したときに読んだ外観と表示の言語。表示の言語は、起動し直すまで変えない</summary>
    internal static StartupAppearance StartupAppearance { get; private set; } = new(AppTheme.System, null);

    /// <summary>今のテーマ。設定を保存すると変わり、開いているウィンドウとトレイのメニューにすぐ反映する</summary>
    internal static AppTheme Theme { get; private set; }

    public App()
    {
        InitializeComponent();
        // 表示の言語 (設定の Language) とテーマ (Theme)。ウィンドウやメニューを作る前に決める
        LoadAppearance();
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
            NativeDialog.Info(string.Format(Strings.AlreadyRunning, AppInfoProvider.GetProductName()));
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
        _uiSettings.ColorValuesChanged += OnWindowsColorChanged;

        _controller = new SyncController(_logger);
        _controller.StatusChanged += (status, message) => _dispatcher.TryEnqueue(() => ShowStatus(status, message));
        _controller.SyncCompleted += report => _dispatcher.TryEnqueue(() => NotifyReport(report));
        _controller.SyncFailed += ex => _dispatcher.TryEnqueue(() => NotifyFailure(ex));

        _ = StartSyncAsync();
    }

    // ---- 同期 ----

    private async Task StartSyncAsync()
    {
        try
        {
            await _controller.StartAsync(ConfirmFirstSyncAsync);
        }
        catch (SyncSessionException ex) when (ex.Error is SyncSessionError.InvalidSettings or SyncSessionError.PasswordMissing)
        {
            _logger.LogWarning("設定が足りないので同期を始めません: {Message}", ex.Message);
            ShowStatus(SyncStatus.Stopped, Strings.StatusSettingsRequired);
            OpenSettings(string.Format(Strings.SettingsRequiredMessage, ex.Message));
        }
        catch (SyncSessionException ex)
        {
            _logger.LogWarning("同期を始められません: {Message}", ex.Message);
            ShowStatus(SyncStatus.Error, ex.Message);
            Notify(Strings.NotifyCannotStartTitle, ex.Message, NotificationLevel.Error);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "同期を始められませんでした");
            ShowStatus(SyncStatus.Error, string.Format(Strings.StatusCannotStart, ex.Message));
            NotifyFailure(ex);
        }
    }

    /// <summary>初回の同期ですることを見せて、確認を取る。同期を始めるのを取りやめたら (保存や終了など)、画面を閉じて false を返す</summary>
    private async Task<bool> ConfirmFirstSyncAsync(IReadOnlyList<FirstSyncPlan> plans, CancellationToken cancellationToken)
    {
        var window = new FirstSyncWindow(plans);
        _firstSyncWindow = window;
        window.Closed += (_, _) => _firstSyncWindow = null;
        // 取りやめるのは UI スレッドなので、そのまま閉じる
        using var closing = cancellationToken.Register(() => _firstSyncWindow?.Close());
        window.Activate();
        return await window.Result;
    }

    private async void OnSyncNow()
    {
        if (_firstSyncWindow is not null)
        {
            // 初回の同期の確認の答えを待っている
            _firstSyncWindow.Activate();
            return;
        }
        // 初回の同期を取りやめた組があれば、始め直して、もう一度確認する。つながるのを待っているときは、すぐに試す
        if (_controller.IsRunning && !_controller.HasSkippedFirstSync)
        {
            _controller.SyncNow();
        }
        else
        {
            await StartSyncAsync();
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
        _syncNowItem = new MenuFlyoutItem { Command = new RelayCommand(OnSyncNow) };
        _pauseItem = new MenuFlyoutItem { Command = new RelayCommand(OnPauseOrResume) };
        _syncFolderItem = new MenuFlyoutItem();
        _syncFoldersItem = new MenuFlyoutSubItem();
        _settingsItem = new MenuFlyoutItem { Command = new RelayCommand(() => OpenSettings()) };
        _logItem = new MenuFlyoutItem { Command = new RelayCommand(OpenLogFolder) };
        _exitItem = new MenuFlyoutItem { Command = new RelayCommand(ExitApp) };
        UpdateMenuTexts();
        _menu = new MenuFlyout { AreOpenCloseAnimationsEnabled = false };
        _menu.Items.Add(_statusItem);
        _menu.Items.Add(new MenuFlyoutSeparator());
        _menu.Items.Add(_syncNowItem);
        _menu.Items.Add(_pauseItem);
        _menu.Items.Add(_syncFolderItem);
        _menu.Items.Add(_settingsItem);
        _menu.Items.Add(_logItem);
        _menu.Items.Add(new MenuFlyoutSeparator());
        _menu.Items.Add(_exitItem);
        UpdateSyncFolderMenu();
        ApplyMenuTheme();

        _trayIcon = new TaskbarIcon
        {
            ToolTipText = AppInfoProvider.GetProductName(),
            ContextMenuMode = ContextMenuMode.PopupMenu,
            MenuActivation = PopupActivationMode.LeftOrRightClick,
            NoLeftClickDelay = true,
            ContextFlyout = _menu,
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
        _pauseItem.Text = status == SyncStatus.Paused ? Strings.TrayMenuResume : Strings.TrayMenuPause;
        _pauseItem.IsEnabled = _controller.IsRunning;
        _syncNowItem.IsEnabled = status != SyncStatus.Paused;
    }

    /// <summary>メニューの文字列を、今の表示言語にする (言語の設定を変えたときにも呼ぶ)</summary>
    private void UpdateMenuTexts()
    {
        _syncNowItem.Text = Strings.TrayMenuSyncNow;
        _pauseItem.Text = _controller?.Status == SyncStatus.Paused ? Strings.TrayMenuResume : Strings.TrayMenuPause;
        _syncFolderItem.Text = Strings.TrayMenuOpenSyncFolder;
        _syncFoldersItem.Text = Strings.TrayMenuOpenSyncFolder;
        _settingsItem.Text = Strings.TrayMenuSettings;
        _logItem.Text = Strings.TrayMenuOpenLogs;
        _exitItem.Text = Strings.TrayMenuExit;
    }

    /// <summary>
    /// 「同期フォルダーを開く」を、設定の組に合わせる。組が 1 つ以下なら項目 1 つ、2 つ以上ならフォルダーを選ぶサブメニューにする
    /// (設定を保存したときにも呼ぶ)
    /// </summary>
    private void UpdateSyncFolderMenu()
    {
        List<string> folders;
        try
        {
            folders = SettingsStore.Load(AppPaths.SettingsFile).Folders.Select(f => f.LocalFolder).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            folders = [];
        }

        MenuFlyoutItemBase item;
        if (folders.Count <= 1)
        {
            var folder = folders.FirstOrDefault();
            _syncFolderItem.Command = new RelayCommand(() => OpenSyncFolder(folder));
            item = _syncFolderItem;
        }
        else
        {
            _syncFoldersItem.Items.Clear();
            foreach (var folder in folders)
            {
                _syncFoldersItem.Items.Add(new MenuFlyoutItem { Text = folder, Command = new RelayCommand(() => OpenSyncFolder(folder)) });
            }
            item = _syncFoldersItem;
        }
        var index = _menu.Items.IndexOf(_syncFolderItem);
        if (index < 0)
        {
            index = _menu.Items.IndexOf(_syncFoldersItem);
        }
        if (_menu.Items[index] != item)
        {
            _menu.Items[index] = item;
        }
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

    // ---- 通知 (開発指示書 9 章: 競合、認証エラー、読み取り専用のメモ、文字コード) ----

    private void NotifyReport(SyncReport report)
    {
        _authErrorNotified = false;
        var conflicts = report.Of(SyncActionKind.Conflict).ToList();
        if (conflicts.Count > 0)
        {
            Notify(Strings.NotifyConflictTitle,
                string.Format(Strings.NotifyConflictMessage, Names(conflicts, a => a.Detail)),
                NotificationLevel.Warning);
        }
        var readOnly = report.Of(SyncActionKind.ReadOnlyDetected).ToList();
        if (readOnly.Count > 0)
        {
            Notify(Strings.NotifyReadOnlyTitle,
                string.Format(Strings.NotifyReadOnlyMessage, Names(readOnly, a => a.RelativePath)),
                NotificationLevel.Info);
        }
        var encodingChanged = report.Of(SyncActionKind.EncodingChanged).ToList();
        if (encodingChanged.Count > 0)
        {
            Notify(Strings.NotifyEncodingChangedTitle,
                string.Format(Strings.NotifyEncodingChangedMessage, Names(encodingChanged, a => a.RelativePath)),
                NotificationLevel.Info);
        }
        var unsupported = report.Of(SyncActionKind.UnsupportedEncoding).ToList();
        if (unsupported.Count > 0)
        {
            Notify(Strings.NotifyUnsupportedEncodingTitle,
                string.Format(Strings.NotifyUnsupportedEncodingMessage, Names(unsupported, a => a.RelativePath)),
                NotificationLevel.Warning);
        }
    }

    private void NotifyFailure(Exception exception)
    {
        if (exception is NoteStoreConnectionException { IsAuthenticationFailure: true } && !_authErrorNotified)
        {
            _authErrorNotified = true;
            Notify(Strings.NotifyAuthFailedTitle, Strings.NotifyAuthFailedMessage, NotificationLevel.Error);
        }
    }

    private static string Names(List<SyncAction> actions, Func<SyncAction, string?> name)
    {
        var names = actions.Select(a => name(a) ?? a.Title ?? "").Take(3).ToList();
        return string.Join("\n", names) + (actions.Count > names.Count ? "\n" + string.Format(Strings.NotifyMore, actions.Count - names.Count) : "");
    }

    /// <summary>通知を出す。前の通知を出したばかりなら、間隔をあけて順番に出す (UI スレッドで呼ぶ)</summary>
    private void Notify(string title, string message, NotificationLevel level)
    {
        _notifications.Add(title, message, level);
        if (_notificationTimer is null)
        {
            _notificationTimer = _dispatcher.CreateTimer();
            _notificationTimer.Interval = NotificationInterval;
            _notificationTimer.Tick += (_, _) => ShowNextNotification();
        }
        if (!_notificationTimer.IsRunning)
        {
            _notificationTimer.Start();
            ShowNextNotification();
        }
    }

    private void ShowNextNotification()
    {
        if (_notifications.Take() is not { } notification)
        {
            _notificationTimer?.Stop();
            return;
        }
        try
        {
            _trayIcon?.ShowNotification(notification.Title, notification.Message, notification.Level switch
            {
                NotificationLevel.Error => NotificationIcon.Error,
                NotificationLevel.Warning => NotificationIcon.Warning,
                _ => NotificationIcon.Info,
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "通知を出せませんでした: {Title}", notification.Title);
        }
    }

    /// <summary>終わるときに、まだ出していない通知があれば、ログに残す (トレイアイコンを消すと、もう出せないため)</summary>
    private void LogPendingNotifications()
    {
        foreach (var notification in _notifications.Pending)
        {
            _logger.LogInformation("出す前に終わる通知: {Title} {Message}", notification.Title, notification.Message);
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
        _settingsWindow.Saved += async () =>
        {
            // テーマはすぐに反映する。表示の言語は、起動し直したときに切り替わる
            ApplyThemeSetting();
            UpdateSyncFolderMenu();
            await StartSyncAsync();
        };
        _settingsWindow.RestartRequested += RestartAsync;
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Activate();
    }

    /// <summary>
    /// 設定の Language と Theme を読み、表示の言語を決める。設定ファイルを読めないときは、どちらも Windows に合わせる。
    /// 読めない設定ファイルのことは、同期を始めるときに状態として知らせる
    /// </summary>
    private static void LoadAppearance()
    {
        StartupAppearance = AppAppearanceApplier.Load(new AppearanceSettingsStore(AppPaths.SettingsFile));
        Theme = StartupAppearance.Theme;
        AppAppearanceApplier.ApplyLanguage(StartupAppearance.Language);
    }

    /// <summary>保存したテーマを、開いているウィンドウとトレイのメニューに反映する</summary>
    private void ApplyThemeSetting()
    {
        try
        {
            Theme = AppAppearance.ThemeFromSettingValue(SettingsStore.Load(AppPaths.SettingsFile).Theme);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _logger.LogWarning(ex, "テーマの設定を読めませんでした");
            return;
        }
        if (_settingsWindow is not null)
        {
            AppAppearanceApplier.ApplyTheme(_settingsWindow, Theme);
        }
        if (_firstSyncWindow is not null)
        {
            AppAppearanceApplier.ApplyTheme(_firstSyncWindow, Theme);
        }
        ApplyMenuTheme();
    }

    /// <summary>
    /// トレイのメニューのテーマ。メニューはウィンドウの中身のテーマを引き継がないため、表示する部品 (Presenter) に指定する
    /// </summary>
    private void ApplyMenuTheme()
    {
        // 既定のスタイル (テンプレート) を引き継ぎ、テーマだけを変える
        var style = new Style(typeof(MenuFlyoutPresenter));
        if (Resources.TryGetValue("DefaultMenuFlyoutPresenterStyle", out var baseStyle) && baseStyle is Style based)
        {
            style.BasedOn = based;
        }
        style.Setters.Add(new Setter(FrameworkElement.RequestedThemeProperty, Theme switch
        {
            AppTheme.Light => ElementTheme.Light,
            AppTheme.Dark => ElementTheme.Dark,
            // 「Windows の設定に合わせる」は、Windows の今のモードを明示する。
            // Default のままでは、起動したときのモードから変わらないことがあるため (Windows のモードが変わると、OnWindowsColorChanged で指定し直す)
            _ => IsWindowsDarkMode() ? ElementTheme.Dark : ElementTheme.Light,
        }));
        _menu.MenuFlyoutPresenterStyle = style;
    }

    /// <summary>Windows のアプリ モードがダークか (背景色が暗いか)</summary>
    private bool IsWindowsDarkMode()
    {
        var background = _uiSettings.GetColorValue(Windows.UI.ViewManagement.UIColorType.Background);
        return background.R + background.G + background.B < 3 * 128;
    }

    /// <summary>Windows の色の設定が変わった (別のスレッドから来る)。「Windows の設定に合わせる」なら、トレイのメニューを合わせ直す</summary>
    private void OnWindowsColorChanged(Windows.UI.ViewManagement.UISettings sender, object args) =>
        _dispatcher.TryEnqueue(() =>
        {
            if (Theme == AppTheme.System && _trayIcon is not null)
            {
                ApplyMenuTheme();
            }
        });

    /// <summary>
    /// アプリを起動し直す (表示の言語を切り替えるため)。同期を止め、多重起動の防止を解いてから起動し直す。
    /// 初回の同期を確かめている間なら、確認画面を閉じて取りやめる (起動し直したあとに、もう一度確かめる)。
    /// 起動し直せなかったら、元どおりに同期を始め直し、理由を含む知らせを返す
    /// </summary>
    private async Task<string?> RestartAsync()
    {
        _logger.LogInformation("表示の言語を切り替えるため、起動し直します");
        await _controller.StopAsync();
        LogPendingNotifications();
        _instanceMutex?.ReleaseMutex();
        _instanceMutex?.Dispose();
        _instanceMutex = null;
        // 終わったあとにトレイにアイコンが残らないよう、先に消す (ShowStatus と Notify は null なら何もしない)
        var trayIcon = _trayIcon;
        _trayIcon = null;
        trayIcon?.Dispose();

        // 成功すると、ここからは戻らない
        var reason = AppAppearanceApplier.Restart();

        _logger.LogWarning("起動し直せませんでした: {Reason}", reason);
        _instanceMutex = new Mutex(initiallyOwned: true, InstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            // ほかの NoteBridge が先に持った。持っていない Mutex は、終わるときに手放さない
            _logger.LogWarning("多重起動の防止を取り直せませんでした");
            _instanceMutex.Dispose();
            _instanceMutex = null;
        }
        // 保存した設定 (テーマと同期するフォルダー) で、メニューを作り直して同期を始め直す
        CreateTrayIcon();
        ApplyThemeSetting();
        _ = StartSyncAsync();
        return string.Format(Strings.RestartFailed, reason);
    }

    private void OpenSyncFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            OpenSettings(Strings.SyncFolderNotFound);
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
        if (_exiting)
        {
            return;
        }
        _exiting = true;
        _logger.LogInformation("終了します");
        // 初回の同期の確認画面が開いていれば、ここで閉じる
        await _controller.StopAsync();
        LogPendingNotifications();
        _settingsWindow?.Close();

        // 同期を止めたときの状態の知らせ (ShowStatus) は UI スレッドにあとから届くため、
        // 先に null にして、破棄したアイコンに触らないようにする (ShowStatus と Notify は null なら何もしない)
        var trayIcon = _trayIcon;
        _trayIcon = null;
        trayIcon?.Dispose();
        _instanceMutex?.ReleaseMutex();
        _instanceMutex?.Dispose();
        _loggerFactory?.Dispose();
        Exit();
    }
}
