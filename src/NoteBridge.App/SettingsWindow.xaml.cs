using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NoteBridge.App.Resources;
using NoteBridge.App.Services;
using NoteBridge.Core;
using NoteBridge.Core.Credentials;
using NoteBridge.Core.Notes;
using NoteBridge.Core.Services;
using Windows.Graphics;
using Windows.Storage.Pickers;

namespace NoteBridge.App;

/// <summary>
/// 設定画面。保存すると settings.json とアプリパスワード (資格情報マネージャー) を書き、<see cref="Saved"/> で知らせる。
/// アプリパスワードは、認証できたときだけ保存する。
/// </summary>
public sealed partial class SettingsWindow : Window
{
    private readonly NoteBridgeSettings _original;
    private readonly ILogger _logger;

    /// <param name="message">開いたときに出す知らせ (設定が足りないときなど)</param>
    internal SettingsWindow(ILogger logger, string? message = null)
    {
        InitializeComponent();
        _logger = logger;
        // 表示言語に合わせて日本語名と英語名を切り替える
        Title = string.Format(Strings.SettingsWindowTitle, AppInfoProvider.GetProductName());
        WindowIcon.Apply(AppWindow);
        AppWindow.Resize(new SizeInt32(680, 860));

        _original = SettingsStore.Load(AppPaths.SettingsFile);
        LocalFolderBox.Text = _original.LocalFolder;
        UserNameBox.Text = _original.Imap.UserName;
        FolderBox.Text = _original.Imap.Folder;
        ExtensionsBox.Text = string.Join(", ", _original.Extensions);
        NewFileExtensionBox.Text = _original.NewFileExtension;
        EncodingBox.Text = _original.NewFileEncoding;
        NewLineBox.SelectedItem = _original.NewFileNewLine.Trim().ToUpperInvariant() == "LF" ? "LF" : "CRLF";
        HistoryBox.Value = _original.HistoryGenerations;
        PropagateDeletesBox.IsChecked = _original.PropagateLocalDeletes;
        PollIntervalBox.Value = _original.PollIntervalSeconds;
        DebounceBox.Value = _original.DebounceMilliseconds;
        UseImapIdleBox.IsChecked = _original.UseImapIdle;
        StartWithWindowsBox.IsChecked = _original.StartWithWindows;
        DryRunBox.IsChecked = _original.DryRun;
        // 日本語と English は、どちらの言語の画面でもその言語の名前で出す
        LanguageBox.Items.Add(new ComboBoxItem { Content = Strings.SettingsLanguageAuto, Tag = AppLanguage.AUTO });
        LanguageBox.Items.Add(new ComboBoxItem { Content = "日本語", Tag = AppLanguage.JAPANESE });
        LanguageBox.Items.Add(new ComboBoxItem { Content = "English", Tag = AppLanguage.ENGLISH });
        var language = AppLanguage.IsValid(_original.Language) ? _original.Language.Trim().ToLowerInvariant() : AppLanguage.AUTO;
        LanguageBox.SelectedItem = LanguageBox.Items.Cast<ComboBoxItem>().First(item => (string)item.Tag == language);
        UserNameBox.TextChanged += (_, _) => UpdatePasswordHint();
        UpdatePasswordHint();

        if (message is not null)
        {
            ShowMessage(InfoBarSeverity.Warning, message);
        }
    }

    /// <summary>保存した (同期対象を変えたら true。対応付けを消して初回の同期からやり直す)</summary>
    internal event Action<bool>? Saved;

    private string UserName => UserNameBox.Text.Trim();

    /// <summary>入力されたアプリパスワード (Google が見せる 4 文字ごとの空白は除く)</summary>
    private string EnteredPassword => PasswordBox.Password.Replace(" ", "", StringComparison.Ordinal);

    private ImapSettings ImapFor(string userName) => new()
    {
        Host = _original.Imap.Host,
        Port = _original.Imap.Port,
        UserName = userName,
        Folder = FolderBox.Text.Trim(),
    };

    private void UpdatePasswordHint()
    {
        var stored = UserName.Length > 0 && WindowsCredentialStore.Read(WindowsCredentialStore.ImapTargetName(ImapFor(UserName))) is not null;
        PasswordHint.Text = stored
            ? Strings.SettingsPasswordHintStored
            : Strings.SettingsPasswordHintNew;
    }

    private async void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        picker.FileTypeFilter.Add("*");
        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null)
        {
            LocalFolderBox.Text = folder.Path;
        }
    }

    private async void OnTestClick(object sender, RoutedEventArgs e)
    {
        if (UserName.Length == 0)
        {
            ShowMessage(InfoBarSeverity.Error, Strings.SettingsEnterAddress);
            return;
        }
        var imap = ImapFor(UserName);
        var password = EnteredPassword.Length > 0 ? EnteredPassword : WindowsCredentialStore.Read(WindowsCredentialStore.ImapTargetName(imap));
        if (string.IsNullOrEmpty(password))
        {
            ShowMessage(InfoBarSeverity.Error, Strings.SettingsEnterPassword);
            return;
        }

        SetBusy(true);
        try
        {
            using var client = await ImapConnection.ConnectAsync(imap, password);
            var folders = await ImapFolders.ListNoteFoldersAsync(client);
            await client.DisconnectAsync(quit: true);
            var current = FolderBox.Text;
            FolderBox.ItemsSource = folders;
            FolderBox.Text = current;
            ShowMessage(InfoBarSeverity.Success, folders.Count > 0
                ? Strings.SettingsConnected
                : Strings.SettingsConnectedNoNotes);
        }
        catch (AuthenticationException)
        {
            ShowMessage(InfoBarSeverity.Error, Strings.SettingsAuthFailed);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "接続テストに失敗しました");
            ShowMessage(InfoBarSeverity.Error, string.Format(Strings.SettingsConnectFailed, ex.Message));
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var settings = BuildSettings();
        var errors = settings.Validate().ToList();
        if (errors.Count > 0)
        {
            ShowMessage(InfoBarSeverity.Error, string.Join("\n", errors));
            return;
        }

        SetBusy(true);
        try
        {
            if (!await SavePasswordAsync(settings.Imap))
            {
                return;
            }

            var targetChanged = _original.Validate().Count == 0 && _original.DescribeSyncTarget() != settings.DescribeSyncTarget();
            if (targetChanged && !await ConfirmTargetChangeAsync())
            {
                return;
            }

            SettingsStore.Save(AppPaths.SettingsFile, settings);
            StartupRegistration.Apply(settings.StartWithWindows);
            _logger.LogInformation("設定を保存しました (同期対象の変更: {TargetChanged})", targetChanged);
            Saved?.Invoke(targetChanged);
            Close();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "設定を保存できませんでした");
            ShowMessage(InfoBarSeverity.Error, string.Format(Strings.SettingsSaveFailed, ex.Message));
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();

    private NoteBridgeSettings BuildSettings() => new()
    {
        LocalFolder = LocalFolderBox.Text.Trim(),
        Extensions = ExtensionsBox.Text
            .Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.StartsWith('.') ? x : "." + x)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList(),
        Imap = ImapFor(UserName),
        PollIntervalSeconds = ToInt(PollIntervalBox.Value, _original.PollIntervalSeconds),
        DebounceMilliseconds = ToInt(DebounceBox.Value, _original.DebounceMilliseconds),
        UseImapIdle = UseImapIdleBox.IsChecked == true,
        PropagateLocalDeletes = PropagateDeletesBox.IsChecked == true,
        NewFileEncoding = EncodingBox.Text.Trim(),
        NewFileNewLine = NewLineBox.SelectedItem as string ?? "CRLF",
        NewFileExtension = NewFileExtensionBox.Text.Trim() is { Length: > 0 } ext && !ext.StartsWith('.') ? "." + ext : NewFileExtensionBox.Text.Trim(),
        HistoryGenerations = ToInt(HistoryBox.Value, _original.HistoryGenerations),
        StartWithWindows = StartWithWindowsBox.IsChecked == true,
        Language = (LanguageBox.SelectedItem as ComboBoxItem)?.Tag as string ?? AppLanguage.AUTO,
        DryRun = DryRunBox.IsChecked == true,
    };

    private static int ToInt(double value, int fallback) => double.IsNaN(value) ? fallback : (int)Math.Round(value);

    /// <summary>入力されたアプリパスワードを、認証できたら保存する。入力が無ければ、保存済みのものがあるかを確かめる</summary>
    private async Task<bool> SavePasswordAsync(ImapSettings imap)
    {
        var targetName = WindowsCredentialStore.ImapTargetName(imap);
        var password = EnteredPassword;
        if (password.Length == 0)
        {
            if (WindowsCredentialStore.Read(targetName) is null)
            {
                ShowMessage(InfoBarSeverity.Error, Strings.SettingsEnterPassword);
                return false;
            }
            return true;
        }

        try
        {
            using var client = await ImapConnection.ConnectAsync(imap, password);
            await client.DisconnectAsync(quit: true);
        }
        catch (AuthenticationException)
        {
            ShowMessage(InfoBarSeverity.Error, Strings.SettingsPasswordRejected);
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "アプリパスワードを確かめられませんでした");
            ShowMessage(InfoBarSeverity.Error, string.Format(Strings.SettingsPasswordUnverified, ex.Message));
            return false;
        }
        WindowsCredentialStore.Write(targetName, imap.UserName, password);
        PasswordBox.Password = "";
        _logger.LogInformation("アプリパスワードを資格情報マネージャーに保存しました ({Target})", targetName);
        return true;
    }

    private async Task<bool> ConfirmTargetChangeAsync()
    {
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = Strings.TargetChangeTitle,
            Content = Strings.TargetChangeMessage,
            PrimaryButtonText = Strings.TargetChangeConfirm,
            CloseButtonText = Strings.TargetChangeCancel,
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    // ---- アプリの情報 (StoreReleaseKit の決まり) ----

    /// <summary>
    /// 「このアプリについて」ボタンのクリックイベントを処理します。
    /// アプリ名・バージョン・著作権表記をダイアログで表示します。
    /// </summary>
    /// <param name="sender">イベント発生元。</param>
    /// <param name="e">イベント引数。</param>
    private async void OnAboutButtonClick(object sender, RoutedEventArgs e)
    {
        await ShowMessageAsync(
            string.Format(Strings.AboutTitle, AppInfoProvider.GetProductName()),
            AppInfoProvider.CreateAboutMessage());
    }

    /// <summary>
    /// 「ライセンス情報」ボタンのクリックイベントを処理します。
    /// 使用しているソフトウェアのライセンス表示のファイルを、既定のアプリで開きます。
    /// </summary>
    /// <param name="sender">イベント発生元。</param>
    /// <param name="e">イベント引数。</param>
    private async void OnThirdPartyNoticesButtonClick(object sender, RoutedEventArgs e)
    {
        var path = AppInfoProvider.ThirdPartyNoticesPath;
        try
        {
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ライセンス情報のファイルを開けませんでした: {Path}", path);
            await ShowMessageAsync(
                Strings.LicenseButton,
                string.Format(Strings.LicenseOpenFailed, path, ex.Message));
        }
    }

    /// <summary>
    /// 「使い方」ボタンのクリックイベントを処理します。
    /// 表示言語の使い方ガイドを、既定のブラウザーで開きます。
    /// </summary>
    /// <param name="sender">イベント発生元。</param>
    /// <param name="e">イベント引数。</param>
    private async void OnUserGuideButtonClick(object sender, RoutedEventArgs e)
    {
        var url = AppInfoProvider.UserGuideUrl;
        try
        {
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "使い方ガイドを開けませんでした: {Url}", url);
            await ShowMessageAsync(
                Strings.UserGuideButton,
                string.Format(Strings.UserGuideOpenFailed, url, ex.Message));
        }
    }

    /// <summary>
    /// タイトルと本文を設定したダイアログを、OK ボタン付きで表示します。
    /// </summary>
    /// <param name="title">ダイアログのタイトル。</param>
    /// <param name="message">ダイアログの本文。</param>
    /// <returns>ダイアログを閉じるまで待つタスク。</returns>
    private async Task ShowMessageAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
            },
            CloseButtonText = Strings.DialogOk,
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Root.XamlRoot,
        };

        try
        {
            await dialog.ShowAsync();
        }
        catch (Exception)
        {
            // ほかのダイアログを表示中などで表示できないときは、何もしない
        }
    }

    private void SetBusy(bool busy)
    {
        TestProgress.IsActive = busy;
        TestButton.IsEnabled = !busy;
        SaveButton.IsEnabled = !busy;
    }

    private void ShowMessage(InfoBarSeverity severity, string text)
    {
        Message.Severity = severity;
        Message.Message = text;
        Message.IsOpen = true;
    }
}
