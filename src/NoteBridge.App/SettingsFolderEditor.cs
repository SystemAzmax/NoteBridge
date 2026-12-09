using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NoteBridge.App.Resources;
using NoteBridge.Core;
using NoteBridge.Core.Local;
using Windows.Storage.Pickers;

namespace NoteBridge.App;

/// <summary>
/// 設定画面の、同期するフォルダーの組 1 つ分の入力欄 (ローカルのフォルダー、メモのフォルダー、同期するファイル)。
/// メモのフォルダーは、接続テストで読んだ一覧から選ぶか、入力するか、ボタンで作る (作るのは設定画面が行う)。
/// 同期するファイルは、フォルダーにある同期できるファイルを一覧にして、チェックで選ぶ。
/// 選んだのに見つからないファイルも、選んだまま一覧に残す (ファイルを戻したら、また同期する)
/// </summary>
internal sealed class SettingsFolderEditor
{
    private readonly Window _owner;
    private readonly Func<IReadOnlyList<string>> _extensions;
    private readonly HashSet<string> _checked;
    private readonly TextBlock _title;
    private readonly TextBox _localFolderBox;
    private readonly ComboBox _imapFolderBox;
    private readonly RadioButton _allFilesButton;
    private readonly RadioButton _selectedFilesButton;
    private readonly StackPanel _fileList;
    private readonly ScrollViewer _fileListScroller;

    /// <param name="owner">フォルダーを選ぶダイアログの親</param>
    /// <param name="extensions">同期する拡張子 (設定画面に今入力されているもの)</param>
    public SettingsFolderEditor(Window owner, SyncFolderSettings folder, Func<IReadOnlyList<string>> extensions)
    {
        _owner = owner;
        _extensions = extensions;
        _checked = new HashSet<string>(folder.Files, StringComparer.OrdinalIgnoreCase);

        _title = new TextBlock { Style = Resource<Style>("BodyStrongTextBlockStyle"), VerticalAlignment = VerticalAlignment.Center };
        RemoveButton = new Button { Content = Strings.SettingsRemoveFolder };
        RemoveButton.Click += (_, _) => RemoveRequested?.Invoke(this);
        var header = new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } } };
        header.Children.Add(_title);
        Grid.SetColumn(RemoveButton, 1);
        header.Children.Add(RemoveButton);

        _localFolderBox = new TextBox { Text = folder.LocalFolder, PlaceholderText = @"C:\Users\...\Documents\Notes" };
        _localFolderBox.TextChanged += (_, _) => RefreshFiles();
        var browse = new Button { Content = Strings.SettingsBrowse };
        browse.Click += OnBrowseClick;
        var localRow = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } } };
        localRow.Children.Add(_localFolderBox);
        Grid.SetColumn(browse, 1);
        localRow.Children.Add(browse);
        var local = new StackPanel { Spacing = 4 };
        local.Children.Add(new TextBlock { Text = Strings.SettingsLocalFolder });
        local.Children.Add(localRow);

        _imapFolderBox = new ComboBox
        {
            Header = Strings.SettingsImapFolder,
            IsEditable = true,
            MinWidth = 320,
            PlaceholderText = "Notes/...",
            Text = folder.ImapFolder,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        ShowTextWhenLoaded(_imapFolderBox);
        // iPhone のメモアプリでは Gmail の下にフォルダーを作れないので、ここで作れるようにする
        var createImapFolder = new Button { Content = Strings.SettingsCreateImapFolder, VerticalAlignment = VerticalAlignment.Bottom };
        createImapFolder.Click += (_, _) => CreateImapFolderRequested?.Invoke(this);
        var imapRow = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } } };
        imapRow.Children.Add(_imapFolderBox);
        Grid.SetColumn(createImapFolder, 1);
        imapRow.Children.Add(createImapFolder);

        // RadioButton の組は、組ごとに別の名前にする (同じ名前だと画面全体で 1 つだけしか選べない)
        var group = Guid.NewGuid().ToString("N");
        _allFilesButton = new RadioButton { Content = Strings.SettingsAllFiles, GroupName = group, IsChecked = folder.AllFiles };
        _selectedFilesButton = new RadioButton { Content = Strings.SettingsSelectedFiles, GroupName = group, IsChecked = !folder.AllFiles };
        _allFilesButton.Checked += (_, _) => UpdateFileListVisibility();
        _selectedFilesButton.Checked += (_, _) => UpdateFileListVisibility();
        _fileList = new StackPanel();
        _fileListScroller = new ScrollViewer { Content = _fileList, MaxHeight = 200, Margin = new Thickness(28, 0, 0, 0) };
        var files = new StackPanel();
        files.Children.Add(_allFilesButton);
        files.Children.Add(_selectedFilesButton);
        files.Children.Add(_fileListScroller);

        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(header);
        body.Children.Add(local);
        body.Children.Add(imapRow);
        body.Children.Add(files);
        View = new Border
        {
            Child = body,
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            BorderBrush = Resource<Brush>("CardStrokeColorDefaultBrush"),
            Background = Resource<Brush>("CardBackgroundFillColorDefaultBrush"),
        };

        RefreshFiles();
        UpdateFileListVisibility();
    }

    /// <summary>設定画面に置く入力欄</summary>
    public Border View { get; }

    /// <summary>この組を消すボタン (組が 1 つしか無いときは押せなくする)</summary>
    public Button RemoveButton { get; }

    /// <summary>この組を消すボタンが押された</summary>
    public event Action<SettingsFolderEditor>? RemoveRequested;

    /// <summary>メモのフォルダーを作るボタンが押された</summary>
    public event Action<SettingsFolderEditor>? CreateImapFolderRequested;

    /// <summary>入力されたメモのフォルダー</summary>
    public string ImapFolder
    {
        get => _imapFolderBox.Text.Trim();
        set => _imapFolderBox.Text = value;
    }

    /// <summary>見出しの番号 (1 から)。検証のメッセージの「同期するフォルダー 1」と合わせる</summary>
    public void SetNumber(int number) => _title.Text = string.Format(Strings.SettingsFolderTitle, number);

    /// <summary>メモのフォルダーの候補 (接続テストで読んだ一覧)</summary>
    public void SetImapFolders(IReadOnlyList<string> folders)
    {
        var current = _imapFolderBox.Text;
        _imapFolderBox.ItemsSource = folders;
        _imapFolderBox.Text = current;
    }

    /// <summary>入力された組</summary>
    public SyncFolderSettings Build() => new()
    {
        LocalFolder = _localFolderBox.Text.Trim(),
        ImapFolder = ImapFolder,
        AllFiles = _selectedFilesButton.IsChecked != true,
        // すべて同期するときも、選んだファイルは残す (選ぶほうに戻したときのため)
        Files = _checked.Order(StringComparer.OrdinalIgnoreCase).ToList(),
    };

    /// <summary>同期するファイルの一覧を作り直す (フォルダーか拡張子を変えたとき)</summary>
    public void RefreshFiles()
    {
        var names = ListFiles(_localFolderBox.Text.Trim());
        _fileList.Children.Clear();
        foreach (var name in names.Union(_checked, StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            var exists = names.Contains(name, StringComparer.OrdinalIgnoreCase);
            var box = new CheckBox
            {
                Content = exists ? name : string.Format(Strings.SettingsFileMissing, name),
                IsChecked = _checked.Contains(name),
            };
            box.Checked += (_, _) => _checked.Add(name);
            box.Unchecked += (_, _) => _checked.Remove(name);
            _fileList.Children.Add(box);
        }
        if (_fileList.Children.Count == 0)
        {
            _fileList.Children.Add(new TextBlock
            {
                Text = Strings.SettingsNoFilesInFolder,
                Foreground = Resource<Brush>("TextFillColorSecondaryBrush"),
                TextWrapping = TextWrapping.Wrap,
            });
        }
    }

    /// <summary>フォルダーにある、同期できるファイルの名前 (拡張子と除外の規則に合うもの。同期と同じ判断にする)</summary>
    private List<string> ListFiles(string folder)
    {
        if (folder.Length == 0 || !Directory.Exists(folder))
        {
            return [];
        }
        try
        {
            return new LocalFolderStore(folder, _extensions(), TextFileFormat.ForNewFile("utf-8", "CRLF"), historyGenerations: 0)
                .ListFiles()
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return [];
        }
    }

    private void UpdateFileListVisibility() =>
        _fileListScroller.Visibility = _selectedFilesButton.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

    private async void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(_owner));
        picker.FileTypeFilter.Add("*");
        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null)
        {
            _localFolderBox.Text = folder.Path;
        }
    }

    /// <summary>
    /// 入力もできる ComboBox (IsEditable) は、画面に出る前に Text を設定しても、入力欄に出ないことがある。
    /// 画面に出たときに、設定してある Text を入れ直す (設定画面の文字コードの欄でも使う)
    /// </summary>
    internal static void ShowTextWhenLoaded(ComboBox box)
    {
        box.Loaded += (_, _) =>
        {
            var text = box.Text;
            if (!string.IsNullOrEmpty(text))
            {
                // 同じ値を入れても変わったことにならないので、いったん空にする
                box.Text = "";
                box.Text = text;
            }
        };
    }

    private static T Resource<T>(string key) => (T)Application.Current.Resources[key];
}
