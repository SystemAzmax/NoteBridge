using MailKit;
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

namespace NoteBridge.App;

/// <summary>
/// 設定画面。保存すると settings.json とアプリパスワード (資格情報マネージャー) を書き、<see cref="Saved"/> で知らせる。
/// アプリパスワードは、認証できたときだけ保存する。
/// 同期するフォルダーの組は、組ごとの入力欄 (<see cref="SettingsFolderEditor"/>) を並べ、5 組まで足せる。
/// </summary>
public sealed partial class SettingsWindow : Window
{
    private readonly NoteBridgeSettings _original;
    private readonly ILogger _logger;
    private readonly List<SettingsFolderEditor> _folderEditors = [];

    /// <summary>メモのフォルダーの候補 (接続テストで読んだ一覧)</summary>
    private IReadOnlyList<string> _imapFolders = [];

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
        UserNameBox.Text = _original.Imap.UserName;
        ExtensionsBox.Text = string.Join(", ", _original.Extensions);
        FoldersHint.Text = string.Format(Strings.SettingsFoldersHint, NoteBridgeSettings.MaxFolders);
        foreach (var folder in _original.Folders)
        {
            AddFolderEditor(folder);
        }
        if (_folderEditors.Count == 0)
        {
            AddFolderEditor(new SyncFolderSettings { ImapFolder = NoteBridgeSettings.DefaultImapFolder });
        }
        // 拡張子を変えたら、組ごとの同期するファイルの一覧を作り直す
        ExtensionsBox.LostFocus += (_, _) => _folderEditors.ForEach(editor => editor.RefreshFiles());
        NewFileExtensionBox.Text = _original.NewFileExtension;
        EncodingBox.Text = _original.NewFileEncoding;
        SettingsFolderEditor.ShowTextWhenLoaded(EncodingBox);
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

    /// <summary>保存した</summary>
    internal event Action? Saved;

    private string UserName => UserNameBox.Text.Trim();

    /// <summary>入力されたアプリパスワード (Google が見せる 4 文字ごとの空白は除く)</summary>
    private string EnteredPassword => PasswordBox.Password.Replace(" ", "", StringComparison.Ordinal);

    private ImapSettings ImapFor(string userName) => new()
    {
        Host = _original.Imap.Host,
        Port = _original.Imap.Port,
        UserName = userName,
    };

    private void UpdatePasswordHint()
    {
        // 見本モード (スクリーンショット用) は、アプリパスワードを使わないので、保存済みとして見せる
        var stored = UserName.Length > 0
            && (SampleMode.IsEnabled || WindowsCredentialStore.Read(WindowsCredentialStore.ImapTargetName(ImapFor(UserName))) is not null);
        PasswordHint.Text = stored
            ? Strings.SettingsPasswordHintStored
            : Strings.SettingsPasswordHintNew;
    }

    private void AddFolderEditor(SyncFolderSettings folder)
    {
        var editor = new SettingsFolderEditor(this, folder, ParseExtensions);
        editor.SetImapFolders(_imapFolders);
        editor.RemoveRequested += RemoveFolderEditor;
        editor.CreateImapFolderRequested += OnCreateImapFolderRequested;
        _folderEditors.Add(editor);
        FolderList.Children.Add(editor.View);
        UpdateFolderEditors();
    }

    private void RemoveFolderEditor(SettingsFolderEditor editor)
    {
        if (_folderEditors.Count <= 1)
        {
            return;
        }
        _folderEditors.Remove(editor);
        FolderList.Children.Remove(editor.View);
        UpdateFolderEditors();
    }

    /// <summary>組の番号を振り直し、足す・消すボタンを押せるかを決める (1〜5 組)</summary>
    private void UpdateFolderEditors()
    {
        for (var i = 0; i < _folderEditors.Count; i++)
        {
            _folderEditors[i].SetNumber(i + 1);
            _folderEditors[i].RemoveButton.IsEnabled = _folderEditors.Count > 1;
        }
        AddFolderButton.IsEnabled = _folderEditors.Count < NoteBridgeSettings.MaxFolders;
    }

    private void OnAddFolderClick(object sender, RoutedEventArgs e) => AddFolderEditor(new SyncFolderSettings());

    /// <summary>
    /// 接続に使うアドレスとアプリパスワード (入力されたもの、無ければ保存済みのもの)。
    /// 足りなければメッセージを出して false を返す
    /// </summary>
    private bool TryGetConnection(out ImapSettings imap, out string password)
    {
        imap = ImapFor(UserName);
        password = "";
        if (UserName.Length == 0)
        {
            ShowMessage(InfoBarSeverity.Error, Strings.SettingsEnterAddress);
            return false;
        }
        password = EnteredPassword.Length > 0 ? EnteredPassword : WindowsCredentialStore.Read(WindowsCredentialStore.ImapTargetName(imap)) ?? "";
        if (password.Length == 0)
        {
            ShowMessage(InfoBarSeverity.Error, Strings.SettingsEnterPassword);
            return false;
        }
        return true;
    }

    private async void OnTestClick(object sender, RoutedEventArgs e)
    {
        if (!TryGetConnection(out var imap, out var password))
        {
            return;
        }

        SetBusy(true);
        try
        {
            using var client = await ImapConnection.ConnectAsync(imap, password);
            var folders = await ImapFolders.ListNoteFoldersAsync(client);
            await client.DisconnectAsync(quit: true);
            _imapFolders = folders;
            _folderEditors.ForEach(editor => editor.SetImapFolders(folders));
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

    /// <summary>メモのフォルダーを作る (名前を聞いて Gmail の Notes の下に作り、その組のメモのフォルダーにする)</summary>
    private async void OnCreateImapFolderRequested(SettingsFolderEditor editor)
    {
        if (!TryGetConnection(out var imap, out var password))
        {
            return;
        }
        var name = await AskNewImapFolderNameAsync(editor.ImapFolder);
        if (name is null)
        {
            return;
        }
        if (ImapFolders.ValidateNewFolderName(name) is { } error)
        {
            ShowMessage(InfoBarSeverity.Error, error);
            return;
        }

        SetBusy(true);
        try
        {
            using var client = await ImapConnection.ConnectAsync(imap, password);
            var created = await ImapFolders.CreateNoteFolderAsync(client, name);
            var folders = await ImapFolders.ListNoteFoldersAsync(client);
            await client.DisconnectAsync(quit: true);
            if (created.Created)
            {
                _logger.LogInformation("メモのフォルダーを作りました: {Folder}", created.FullName);
            }
            // 作ったばかりのフォルダーが一覧にまだ出ないことがあるので、足しておく
            _imapFolders = folders.Contains(created.FullName) ? folders : [.. folders.Append(created.FullName).Order(StringComparer.Ordinal)];
            _folderEditors.ForEach(e => e.SetImapFolders(_imapFolders));
            editor.ImapFolder = created.FullName;
            ShowMessage(InfoBarSeverity.Success,
                string.Format(created.Created ? Strings.SettingsImapFolderCreated : Strings.SettingsImapFolderExists, created.FullName));
        }
        catch (AuthenticationException)
        {
            ShowMessage(InfoBarSeverity.Error, Strings.SettingsAuthFailed);
        }
        catch (FolderNotFoundException)
        {
            ShowMessage(InfoBarSeverity.Error, Strings.SettingsConnectedNoNotes);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "メモのフォルダーを作れませんでした");
            ShowMessage(InfoBarSeverity.Error, string.Format(Strings.SettingsImapFolderCreateFailed, ex.Message));
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>作るフォルダーの名前を聞く。取りやめたら null</summary>
    /// <param name="current">今の組のメモのフォルダー (一覧に無い名前なら、それを初めから入れておく)</param>
    private async Task<string?> AskNewImapFolderNameAsync(string current)
    {
        var suggestion = current.StartsWith(ImapFolders.NotesFolder + "/", StringComparison.OrdinalIgnoreCase) && !_imapFolders.Contains(current)
            ? current[(ImapFolders.NotesFolder.Length + 1)..]
            : "";
        var nameBox = new TextBox { Header = Strings.SettingsCreateImapFolderName, Text = suggestion };
        var prefix = new TextBlock { Text = ImapFolders.NotesFolder + "/", VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 6) };
        var nameRow = new Grid { ColumnSpacing = 4, ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() } };
        nameRow.Children.Add(prefix);
        Grid.SetColumn(nameBox, 1);
        nameRow.Children.Add(nameBox);
        var content = new StackPanel { Spacing = 12, MinWidth = 360 };
        content.Children.Add(new TextBlock { Text = Strings.SettingsCreateImapFolderDescription, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(nameRow);

        var dialog = new ContentDialog
        {
            Title = Strings.SettingsCreateImapFolderTitle,
            Content = content,
            PrimaryButtonText = Strings.SettingsCreateImapFolderButton,
            CloseButtonText = Strings.SettingsCancel,
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Root.XamlRoot,
        };
        dialog.Opened += (_, _) => nameBox.Focus(FocusState.Programmatic);
        try
        {
            return await dialog.ShowAsync() == ContentDialogResult.Primary ? nameBox.Text : null;
        }
        catch (Exception)
        {
            // ほかのダイアログを表示中などで表示できないときは、取りやめにする
            return null;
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

            // 組のフォルダーを変えると、その組は別の状態 DB になり、初回の同期 (することを確かめてから同期) からやり直す
            SettingsStore.Save(AppPaths.SettingsFile, settings);
            var startupWarning = await StartupRegistration.ApplyAsync(settings.StartWithWindows);
            _logger.LogInformation("設定を保存しました (同期するフォルダー {Count} 組)", settings.Folders.Count);
            Saved?.Invoke();
            if (startupWarning is not null)
            {
                // 保存はできたので、知らせを読んでから閉じてもらう
                _logger.LogWarning("Windows の起動時に開始するようにできませんでした: {Reason}", startupWarning);
                ShowMessage(InfoBarSeverity.Warning, startupWarning);
                return;
            }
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
        Folders = _folderEditors.Select(editor => editor.Build()).ToList(),
        Extensions = ParseExtensions(),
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

    /// <summary>入力された拡張子 (カンマ・空白・セミコロン区切り。先頭の . は省いてもよい)</summary>
    private List<string> ParseExtensions() => ExtensionsBox.Text
        .Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries)
        .Select(x => x.StartsWith('.') ? x : "." + x)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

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
