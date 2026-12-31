using System.Text.Json;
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

namespace NoteBridge.App;

/// <summary>
/// 設定画面。保存すると settings.json とアプリパスワード (資格情報マネージャー) を書き、<see cref="Saved"/> で知らせる。
/// アプリパスワードは、認証できたときだけ保存する。
/// 同期するフォルダーの組は、組ごとの入力欄 (<see cref="SettingsFolderEditor"/>) を並べ、5 組まで足せる。
/// </summary>
public sealed partial class SettingsWindow : Window
{
    /// <summary>
    /// 画面の最小の幅 (拡大率 100% のとき)。これより狭くすると、横に並べた入力欄 (メモのフォルダーや、文字コードと改行) が切れる
    /// </summary>
    private const int MinWindowWidth = 480;

    private readonly NoteBridgeSettings _original;

    /// <summary>設定ファイルを読めなかったので、既定値を出している。保存するときに、読めなかったファイルを別の名前で残す</summary>
    private bool _keepBrokenFile;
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
        WindowSizer.ApplyInitialSize(this, 680, 860);
        Root.Loaded += (_, _) =>
        {
            ApplyMinimumWidth();
            // 拡大率の違うモニターに移したときに、合わせ直す
            Root.XamlRoot.Changed += (_, _) => ApplyMinimumWidth();
        };
        AppAppearanceApplier.ApplyTheme(this, App.Theme);

        try
        {
            _original = SettingsStore.Load(AppPaths.SettingsFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning(ex, "設定ファイルを読めないので、既定値で設定画面を開きます");
            _original = new NoteBridgeSettings();
            _keepBrokenFile = true;
            var broken = string.Format(Strings.SettingsFileBroken, ex.Message);
            message = message is null ? broken : message + "\n" + broken;
        }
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
        EncodingBox.SelectedItem = _original.NewFileEncoding;
        NewLineBox.SelectedItem = _original.NewFileNewLine.Trim().ToUpperInvariant() == "LF" ? "LF" : "CRLF";
        HistoryBox.Value = _original.HistoryGenerations;
        PropagateDeletesBox.IsChecked = _original.PropagateLocalDeletes;
        PollIntervalBox.Value = _original.PollIntervalSeconds;
        DebounceBox.Value = _original.DebounceMilliseconds;
        UseImapIdleBox.IsChecked = _original.UseImapIdle;
        StartWithWindowsBox.IsChecked = _original.StartWithWindows;
        DryRunBox.IsChecked = _original.DryRun;
        ThemeBox.SelectedIndex = (int)AppAppearance.ThemeFromSettingValue(_original.Theme);
        // 選択肢は AppAppearance.LanguageChoices の順。日本語と English は、どちらの言語の画面でもその言語の名前で出す
        LanguageBox.Items.Add(Strings.SettingsLanguageAuto);
        LanguageBox.Items.Add(AppAppearance.JAPANESE_NAME);
        LanguageBox.Items.Add(AppAppearance.ENGLISH_NAME);
        LanguageBox.SelectedIndex = AppAppearance.LanguageIndex(AppLanguage.ToLanguageTag(_original.Language));
        UpdateRestartInfo();
        Closed += (_, _) => _closed = true;
        UserNameBox.TextChanged += (_, _) => UpdatePasswordHint();
        UpdatePasswordHint();

        if (message is not null)
        {
            ShowMessage(InfoBarSeverity.Warning, message);
        }
    }

    /// <summary>保存した</summary>
    internal event Action? Saved;

    /// <summary>
    /// 設定を保存したあと、アプリを起動し直してほしい (表示の言語を切り替えるため)。
    /// 起動し直せたら戻らない。戻ったら、画面に出す知らせ (起動し直せなかった理由を含む文) を返す
    /// </summary>
    internal event Func<Task<string?>>? RestartRequested;

    /// <summary>画面を閉じた。接続テストなどを待つ間に閉じたら、あとから画面を触らない</summary>
    private bool _closed;

    /// <summary>選んでいるテーマ</summary>
    private AppTheme SelectedTheme => ThemeBox.SelectedIndex is >= 0 and <= (int)AppTheme.Dark ? (AppTheme)ThemeBox.SelectedIndex : AppTheme.System;

    /// <summary>選んでいる表示の言語 (言語タグ)。Windows の設定に合わせるなら null</summary>
    private string? SelectedLanguage => AppAppearance.LanguageAt(LanguageBox.SelectedIndex);

    private string UserName => UserNameBox.Text.Trim();

    /// <summary>入力されたアプリパスワード (Google が見せる 4 文字ごとの空白は除く)</summary>
    private string EnteredPassword => PasswordBox.Password.Replace(" ", "", StringComparison.Ordinal);

    private ImapSettings ImapFor(string userName) => new()
    {
        Host = _original.Imap.Host,
        Port = _original.Imap.Port,
        UserName = userName,
    };

    /// <summary>画面の最小の幅を、今のモニターの拡大率に合わせて決める</summary>
    private void ApplyMinimumWidth()
    {
        if (!_closed)
        {
            WindowSizer.ApplyMinimumWidth(this, MinWindowWidth);
        }
    }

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
            if (_closed)
            {
                return;
            }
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
            if (_closed)
            {
                return;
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
            // ContentDialog はウィンドウの中身のテーマを引き継がない
            RequestedTheme = AppAppearanceApplier.DialogTheme(Root.XamlRoot),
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
        if (await SaveAsync() is { Saved: true, Warning: null })
        {
            Close();
        }
    }

    /// <summary>
    /// 入力を確かめて保存する。保存できなかったら、理由を出して Saved を false にする。
    /// Windows の起動時に開始するようにできなかったときは、保存はできたので、その知らせを出して Warning に返す
    /// </summary>
    /// <param name="notify">
    /// 保存したことを <see cref="Saved"/> で知らせる (同期を始め直す)。
    /// 起動し直すときは、同期を止めるのとぶつからないよう知らせない
    /// </param>
    private async Task<(bool Saved, string? Warning)> SaveAsync(bool notify = true)
    {
        var settings = BuildSettings();
        var errors = settings.Validate().ToList();
        if (errors.Count > 0)
        {
            ShowMessage(InfoBarSeverity.Error, string.Join("\n", errors));
            return (false, null);
        }

        SetBusy(true);
        try
        {
            if (!await SavePasswordAsync(settings.Imap))
            {
                return (false, null);
            }

            if (_keepBrokenFile)
            {
                _logger.LogWarning("読めなかった設定ファイルを残しました: {Path}", SettingsStore.KeepBroken(AppPaths.SettingsFile));
                _keepBrokenFile = false;
            }
            // 組のフォルダーを変えると、その組は別の状態 DB になり、初回の同期 (することを確かめてから同期) からやり直す
            SettingsStore.Save(AppPaths.SettingsFile, settings);
            var startupWarning = await StartupRegistration.ApplyAsync(settings.StartWithWindows);
            _logger.LogInformation("設定を保存しました (同期するフォルダー {Count} 組)", settings.Folders.Count);
            if (notify)
            {
                Saved?.Invoke();
            }
            if (startupWarning is not null)
            {
                // 保存はできたので、知らせを読んでから閉じてもらう
                _logger.LogWarning("Windows の起動時に開始するようにできませんでした: {Reason}", startupWarning);
                ShowMessage(InfoBarSeverity.Warning, startupWarning);
            }
            return (true, startupWarning);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "設定を保存できませんでした");
            ShowMessage(InfoBarSeverity.Error, string.Format(Strings.SettingsSaveFailed, ex.Message));
            return (false, null);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();

    // ---- 外観と表示の言語 (StoreReleaseKit の決まり) ----

    /// <summary>テーマを選んだら、この画面にはすぐに反映する (ほかの画面とトレイのメニューは、保存したときに反映する)</summary>
    private void OnThemeSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        AppAppearanceApplier.ApplyTheme(this, SelectedTheme);

    private void OnLanguageSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateRestartInfo();

    /// <summary>
    /// 起動したときと違う言語になる選び方なら、起動し直すと切り替わることを知らせる。元に戻したら消す。
    /// 日本語の Windows で「Windows の設定に合わせる」から「日本語」にするなど、表示が変わらない選び方では知らせない
    /// </summary>
    private void UpdateRestartInfo() =>
        RestartInfo.IsOpen = AppAppearanceApplier.ResourceLanguage(SelectedLanguage)
            != AppAppearanceApplier.ResourceLanguage(App.StartupAppearance.Language);

    /// <summary>
    /// 「今すぐ再起動」。入力を失わないよう、確かめてから設定を保存し、アプリを起動し直す。
    /// 接続テストや保存の途中は、ボタンを押せない (<see cref="SetBusy"/>)
    /// </summary>
    private async void OnRestartClick(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = Strings.RestartDialogTitle,
            Content = new TextBlock { Text = Strings.RestartDialogMessage, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = Strings.RestartDialogButton,
            CloseButtonText = Strings.SettingsCancel,
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Root.XamlRoot,
            RequestedTheme = AppAppearanceApplier.DialogTheme(Root.XamlRoot),
        };
        try
        {
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }
        }
        catch (Exception)
        {
            // ほかのダイアログを表示中などで表示できないときは、取りやめにする
            return;
        }

        // 保存できなかったときと、知らせ (Windows の起動時に開始できなかった) を出したときは、起動し直さない
        if (await SaveAsync(notify: false) is not { Saved: true, Warning: null } || RestartRequested is null || _closed)
        {
            return;
        }
        SetBusy(true);
        try
        {
            if (await RestartRequested() is { } message)
            {
                ShowMessage(InfoBarSeverity.Warning, message);
            }
        }
        finally
        {
            SetBusy(false);
        }
    }

    private NoteBridgeSettings BuildSettings() => new()
    {
        Folders = _folderEditors.Select(editor => editor.Build()).ToList(),
        Extensions = ParseExtensions(),
        Imap = ImapFor(UserName),
        PollIntervalSeconds = ToInt(PollIntervalBox.Value, _original.PollIntervalSeconds),
        DebounceMilliseconds = ToInt(DebounceBox.Value, _original.DebounceMilliseconds),
        UseImapIdle = UseImapIdleBox.IsChecked == true,
        PropagateLocalDeletes = PropagateDeletesBox.IsChecked == true,
        NewFileEncoding = EncodingBox.SelectedItem as string ?? _original.NewFileEncoding,
        NewFileNewLine = NewLineBox.SelectedItem as string ?? "CRLF",
        NewFileExtension = NewFileExtensionBox.Text.Trim() is { Length: > 0 } ext && !ext.StartsWith('.') ? "." + ext : NewFileExtensionBox.Text.Trim(),
        HistoryGenerations = ToInt(HistoryBox.Value, _original.HistoryGenerations),
        StartWithWindows = StartWithWindowsBox.IsChecked == true,
        Language = AppLanguage.FromLanguageTag(SelectedLanguage),
        Theme = AppAppearance.ThemeToSettingValue(SelectedTheme) ?? "",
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
        await OpenPageAsync(AppInfoProvider.UserGuideUrl, Strings.UserGuideButton, Strings.UserGuideOpenFailed);
    }

    /// <summary>
    /// 「リリースノート」ボタンのクリックイベントを処理します。
    /// 表示言語のリリースノートを、既定のブラウザーで開きます。
    /// </summary>
    /// <param name="sender">イベント発生元。</param>
    /// <param name="e">イベント引数。</param>
    private async void OnReleaseNotesButtonClick(object sender, RoutedEventArgs e)
    {
        await OpenPageAsync(AppInfoProvider.ReleaseNotesUrl, Strings.ReleaseNotesButton, Strings.ReleaseNotesOpenFailed);
    }

    /// <summary>
    /// 「ほかのアプリ」ボタンのクリックイベントを処理します。
    /// 開発者のほかのアプリを紹介するページを、既定のブラウザーで開きます。
    /// </summary>
    /// <param name="sender">イベント発生元。</param>
    /// <param name="e">イベント引数。</param>
    private async void OnMoreAppsButtonClick(object sender, RoutedEventArgs e)
    {
        await OpenPageAsync(AppInfoProvider.MoreAppsUrl, Strings.MoreAppsButton, Strings.MoreAppsOpenFailed);
    }

    /// <summary>
    /// 「アプリを評価する」ボタンのクリックイベントを処理します。
    /// Microsoft Store の、このアプリの評価とレビューの画面を開きます。
    /// </summary>
    /// <param name="sender">イベント発生元。</param>
    /// <param name="e">イベント引数。</param>
    private async void OnRateAppButtonClick(object sender, RoutedEventArgs e)
    {
        await OpenPageAsync(AppInfoProvider.StoreReviewUrl, Strings.RateAppButton, Strings.RateAppOpenFailed);
    }

    /// <summary>
    /// ページを、既定のブラウザーか Microsoft Store アプリで開きます。開けなかったときは、メッセージを表示します。
    /// </summary>
    /// <param name="url">開くページの URL。AppInfoProvider が作ったものだけを渡します。</param>
    /// <param name="title">メッセージのタイトル（ボタンの名前）。</param>
    /// <param name="openFailedFormat">開けなかったときのメッセージ。{0} は URL、{1} は理由。</param>
    /// <returns>開き終えるか、メッセージのダイアログを閉じるまで待つタスク。</returns>
    private async Task OpenPageAsync(string url, string title, string openFailedFormat)
    {
        try
        {
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ページを開けませんでした: {Url}", url);
            await ShowMessageAsync(title, string.Format(openFailedFormat, url, ex.Message));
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
            RequestedTheme = AppAppearanceApplier.DialogTheme(Root.XamlRoot),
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
        if (_closed)
        {
            return;
        }
        TestProgress.IsActive = busy;
        TestButton.IsEnabled = !busy;
        SaveButton.IsEnabled = !busy;
        RestartButton.IsEnabled = !busy;
    }

    private void ShowMessage(InfoBarSeverity severity, string text)
    {
        if (_closed)
        {
            return;
        }
        Message.Severity = severity;
        Message.Message = text;
        Message.IsOpen = true;
    }
}
