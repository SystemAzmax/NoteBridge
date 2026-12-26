#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property Nullable=enable

// Microsoft Store の登録情報に載せるスクリーンショット（1920 × 1080 の PNG）を作るスクリプト。
//
// ビルドしたアプリ（Debug のパッケージなしのビルド）を見本モード（環境変数 NOTEBRIDGE_SAMPLE。src/NoteBridge.Core/Services/SampleMode.cs）で起動し、
// このスクリプトが描いた背景（図形と説明文）の上に、本物のウィンドウとトレイのメニューを重ねて、画面ごと撮る。
// 見本モードのアプリは Gmail に接続せず、見本のメモをメモリー上に置く。設定・状態 DB・ログは見本のフォルダーに置き、
// 本物の設定（%LOCALAPPDATA%\NoteBridge など）と資格情報マネージャーには触れない。
//
// 使い方（.NET 10 SDK のファイルベース実行。リポジトリのルートで実行する）:
//   dotnet build src/NoteBridge.App -p:Platform=x64
//   dotnet run tools/StoreScreenshots/make-screenshots.cs -- [出力フォルダ]
//
// 出力: <出力フォルダ>（既定は artifacts/store-screenshots）の ja-JP と en-US に、01～04 の PNG を作る。
//
// 注意:
// - 撮っている間（1 言語あたり 30 秒ほど）、メインのモニターの右下の 1920 × 1080 に背景のウィンドウを最前面で出し、
//   マウスのカーソルを動かす。撮り終わるまで、マウスとキーボードに触らない。
//   右下にするのは、トレイのメニューを（本物の通知領域と同じく）上に開かせるため。
// - メインのモニターは 1920 × 1080 以上で、拡大率が 100% であることを想定している
//   （拡大率が大きいと、ウィンドウの中身が収まらなくなる）。
// - 同期するフォルダーは C:\Notes の下に作り、撮り終わったら消す（画面に個人のパスが写らないように）。
//   C:\Notes がすでにあれば、何もせずに終わる。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Xml.Linq;
using Path = System.IO.Path;

// 画面の座標を物理ピクセルで扱うため、WPF の初期化より前に DPI 対応 (Per Monitor v2) にする
Native.SetProcessDpiAwarenessContext(new IntPtr(-4));

string outDir = Path.GetFullPath(args.FirstOrDefault() ?? Path.Combine("artifacts", "store-screenshots"));
string exePath = Path.GetFullPath(Path.Combine("src", "NoteBridge.App", "bin", "x64", "Debug", "net10.0-windows10.0.19041.0", "NoteBridge.exe"));
if (!File.Exists(exePath))
{
    Console.Error.WriteLine($"アプリが見つかりません。リポジトリのルートで、先にビルドしてください (dotnet build src/NoteBridge.App -p:Platform=x64): {exePath}");
    return 1;
}

if (Process.GetProcessesByName("NoteBridge").Length > 0)
{
    Console.Error.WriteLine("メモブリッジ (NoteBridge) が動いています。終了してから実行してください。");
    return 1;
}

if (Directory.Exists(SampleData.NotesRoot))
{
    Console.Error.WriteLine($"{SampleData.NotesRoot} がすでにあります。見本の同期フォルダーを作れないので、名前を変えるか消してから実行してください。");
    return 1;
}

string sampleDir = Path.Combine(Path.GetTempPath(), "NoteBridge.store-screenshots");
int exitCode = 0;
Native.GetCursorPos(out var originalCursor);
try
{
    var thread = new Thread(() =>
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                foreach (var language in new[] { ShotLanguage.Japanese, ShotLanguage.English })
                {
                    SampleData.Write(sampleDir, language);
                    string dir = Path.Combine(outDir, language.Folder);
                    Directory.CreateDirectory(dir);
                    await new ScreenshotSession(exePath, sampleDir, dir, language).RunAsync();
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                exitCode = 1;
            }
            finally
            {
                app.Shutdown();
            }
        });
        app.Run();
    });
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
}
finally
{
    SampleData.Delete(sampleDir);
    Native.SetCursorPos(originalCursor.X, originalCursor.Y);
}

if (exitCode == 0)
    Console.WriteLine($"作りました: {outDir}");
return exitCode;

/// <summary>撮る言語と、その言語の文言・見本のデータ。</summary>
sealed record ShotLanguage(
    string Code,
    string Folder,
    string FontFamily,
    string AppName,
    string ResxSuffix,
    string[] DiagramLabels,
    SampleFolder[] SampleFolders,
    Caption[] Captions)
{
    private Dictionary<string, string>? _strings;

    /// <summary>アプリの画面の文字列 (App と Core の resx から読む。ボタンを探すのに使う)</summary>
    public string Text(string key)
    {
        _strings ??= LoadStrings();
        return _strings[key];
    }

    private Dictionary<string, string> LoadStrings()
    {
        var strings = new Dictionary<string, string>();
        foreach (var project in new[] { "NoteBridge.App", "NoteBridge.Core" })
        {
            var path = Path.Combine("src", project, "Resources", $"Strings{ResxSuffix}.resx");
            foreach (var data in XDocument.Load(path).Root!.Elements("data"))
                strings[(string)data.Attribute("name")!] = (string?)data.Element("value") ?? "";
        }

        return strings;
    }

    public static ShotLanguage Japanese { get; } = new(
        "ja", "ja-JP", "Yu Gothic UI", "メモブリッジ", ".ja",
        ["Windows\n.txt・.md ファイル", "Gmail\nメモのフォルダー", "iPhone\n「メモ」アプリ"],
        [
            new("プライベート", "Notes/プライベート", AllFiles: true,
                Files:
                [
                    new("読書メモ.md", "読書メモ\n\n# 今月読んだ本\n- 『はじめてのプログラミング』\n- 『料理の基本』"),
                    new("旅行の持ち物.txt", "旅行の持ち物\n着替え\n充電器\n折りたたみ傘\n常備薬"),
                    new("アイデア.txt", "アイデア\nブログの新しい連載\n週末に試したいレシピ"),
                ],
                Notes:
                [
                    "買い物リスト\n牛乳\n卵\n食パン\nトマト",
                    "週末の予定\n土曜: 図書館、夕方に買い物\n日曜: 掃除、映画",
                    "アイデア\nブログの新しい連載\n週末に試したいレシピ",
                ]),
            new("仕事", "Notes/仕事", AllFiles: false,
                Files:
                [
                    new("議事録.md", "議事録\n\n## 定例ミーティング\n- 進み具合の確認\n- 次回までの宿題"),
                    new("ToDo.txt", "ToDo\n見積もりを送る\n資料を直す\n会議室を予約する"),
                    new("下書き.txt", "下書き\nまだ同期しないメモ"),
                ],
                Notes:
                [
                    "ToDo\n見積もりを送る\n資料を直す\n会議室を予約する",
                ],
                Selected: ["議事録.md", "ToDo.txt"]),
        ],
        [
            new("iPhone のメモと\nテキストファイルを同期",
                "iPhone の「メモ」アプリの Gmail のメモと、\nパソコンの .txt・.md ファイルを、\nGmail を通して双方向に同期します。"),
            new("はじめての同期は\n内容を確かめてから",
                "初回は、作るファイルとメモの一覧を見せて、\n確かめてから同期します。\nメモを完全に削除することはありません。"),
            new("フォルダーごとに\n同期先を選べる",
                "パソコンのフォルダーと Gmail のメモの\nフォルダーの組を、5 組まで設定できます。\n選んだファイルだけの同期もできます。"),
            new("ファイルの形式は\nそのままに",
                "今あるファイルは、文字コードと改行を\n保ったまま書き戻します。上書きする前の\nファイルも、世代を指定して残せます。"),
        ]);

    public static ShotLanguage English { get; } = new(
        "en", "en-US", "Segoe UI", "NoteBridge", "",
        ["Windows\n.txt / .md files", "Gmail\nNotes folder", "iPhone\nNotes app"],
        [
            new("Personal", "Notes/Personal", AllFiles: true,
                Files:
                [
                    new("Reading notes.md", "Reading notes\n\n# Books this month\n- Programming for Beginners\n- Everyday Cooking"),
                    new("Packing list.txt", "Packing list\nClothes\nCharger\nFolding umbrella\nMedicine"),
                    new("Ideas.txt", "Ideas\nNew blog series\nRecipes to try this weekend"),
                ],
                Notes:
                [
                    "Shopping list\nMilk\nEggs\nBread\nTomatoes",
                    "Weekend plans\nSaturday: library, shopping in the evening\nSunday: cleaning, movie",
                    "Ideas\nNew blog series\nRecipes to try this weekend",
                ]),
            new("Work", "Notes/Work", AllFiles: false,
                Files:
                [
                    new("Meeting notes.md", "Meeting notes\n\n## Weekly meeting\n- Progress check\n- Tasks for next time"),
                    new("To-do.txt", "To-do\nSend the estimate\nFix the slides\nBook a meeting room"),
                    new("Draft.txt", "Draft\nNot ready to sync yet"),
                ],
                Notes:
                [
                    "To-do\nSend the estimate\nFix the slides\nBook a meeting room",
                ],
                Selected: ["Meeting notes.md", "To-do.txt"]),
        ],
        [
            new("Sync iPhone notes\nwith text files",
                "Syncs the notes in the iPhone Notes app's Gmail account with .txt and .md files on your PC, in both directions, through Gmail."),
            new("Check the first sync\nbefore it runs",
                "The first time, it lists the files and notes it will create so you can check them before syncing. Notes are never permanently deleted."),
            new("Choose what to sync\nfor each folder",
                "Set up to 5 pairs of a PC folder and a Gmail notes folder. You can also sync only the files you select."),
            new("Keep your file\nformats",
                "Existing files are written back with their original encoding and line endings. Earlier versions can be kept before files are overwritten."),
        ]);
}

sealed record Caption(string Title, string Body);

sealed record SampleFile(string Name, string Text);

/// <summary>見本の同期するフォルダーの組 1 つ (C:\Notes の下のフォルダー、メモのフォルダー、ファイル、iPhone 側のメモ)。</summary>
sealed record SampleFolder(string LocalName, string ImapFolder, bool AllFiles, SampleFile[] Files, string[] Notes, string[]? Selected = null)
{
    public string LocalFolder => Path.Combine(SampleData.NotesRoot, LocalName);
}

/// <summary>アプリに読ませる見本のデータ (設定、iPhone 側のメモ、同期するフォルダーのファイル)。</summary>
static class SampleData
{
    /// <summary>見本の同期するフォルダーを置く場所 (画面に写るので、個人の名前を含まない場所にする)</summary>
    public const string NotesRoot = @"C:\Notes";

    // 見本のアドレス。資料と同じく、伏せ字にする
    private const string UserName = "xxxx@gmail.com";

    public static void Write(string sampleDir, ShotLanguage language)
    {
        Delete(sampleDir);
        string dataDir = Path.Combine(sampleDir, "data");
        Directory.CreateDirectory(dataDir);

        var settings = new Dictionary<string, object?>
        {
            ["Folders"] = language.SampleFolders.Select(f => new Dictionary<string, object?>
            {
                ["LocalFolder"] = f.LocalFolder,
                ["ImapFolder"] = f.ImapFolder,
                ["AllFiles"] = f.AllFiles,
                ["Files"] = f.Selected ?? [],
            }).ToList(),
            ["Extensions"] = new[] { ".txt", ".md" },
            ["Imap"] = new Dictionary<string, object?> { ["UserName"] = UserName },
            ["NewFileEncoding"] = "utf-8",
            ["NewFileNewLine"] = "CRLF",
            ["NewFileExtension"] = ".txt",
            ["HistoryGenerations"] = 10,
            ["StartWithWindows"] = false,
            ["Language"] = language.Code,
        };
        var json = new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        File.WriteAllText(Path.Combine(dataDir, "settings.json"), JsonSerializer.Serialize(settings, json));
        File.WriteAllText(Path.Combine(sampleDir, "notes.json"),
            JsonSerializer.Serialize(language.SampleFolders.ToDictionary(f => f.ImapFolder, f => f.Notes), json));

        foreach (var folder in language.SampleFolders)
        {
            Directory.CreateDirectory(folder.LocalFolder);
            foreach (var file in folder.Files)
                File.WriteAllText(Path.Combine(folder.LocalFolder, file.Name), file.Text.Replace("\n", "\r\n"), new UTF8Encoding(false));
        }
    }

    /// <summary>
    /// 見本のデータと、見本の同期するフォルダー (C:\Notes) を消す。
    /// 終了させたばかりのアプリがログのファイルなどをまだ開いていることがあるので、消せるまで少し待つ。
    /// </summary>
    public static void Delete(string sampleDir)
    {
        foreach (var dir in new[] { sampleDir, NotesRoot })
        {
            for (int i = 0; Directory.Exists(dir); i++)
            {
                try
                {
                    Directory.Delete(dir, recursive: true);
                }
                catch (IOException) when (i < 40)
                {
                    Thread.Sleep(250);
                }
            }
        }
    }
}

/// <summary>1 つの言語で、アプリを起動して 4 枚を撮る。</summary>
sealed class ScreenshotSession(string exePath, string sampleDir, string outDir, ShotLanguage language)
{
    // 撮る範囲の大きさ (物理ピクセル)。場所はメインのモニターの右下 (Stage.OriginX, Stage.OriginY)
    private const int Width = Stage.CanvasWidth;
    private const int Height = Stage.CanvasHeight;

    public async Task RunAsync()
    {
        var stage = new Stage(language);
        stage.Show();
        var start = new ProcessStartInfo(exePath) { UseShellExecute = false };
        start.Environment["NOTEBRIDGE_SAMPLE"] = sampleDir;
        using var process = Process.Start(start)!;
        try
        {
            // カーソルは、撮る範囲の外 (メインのモニターの左上) に置く
            Native.SetCursorPos(100, 100);

            // 初回の同期の画面 (起動するとすぐに出る)
            IntPtr firstSync = await WaitForWindowAsync(process, IntPtr.Zero);
            int firstLeft = Width - 160 - 720;
            await PlaceWindowAsync(firstSync, firstLeft, 230, 720, 620);
            await stage.ShowSceneAsync(1, firstLeft - 120, trayIconX: null);
            Capture(Path.Combine(outDir, "02-first-sync.png"));
            await ClickAsync(await FindAsync(AutomationElement.FromHandle(firstSync), language.Text("FirstSyncSyncButton")));
            await Task.Delay(4000);

            // トレイのメニュー (同期が済んだところ)
            int trayIconX = Width - 240;
            await stage.ShowSceneAsync(0, 940, trayIconX);
            // メニューはカーソルの位置から上に開くため、タスクバーのすぐ上で開いてアイコンを隠さないようにする
            IntPtr menu = await OpenTrayMenuAsync(process, trayIconX, Height - Stage.TaskbarHeight - 4);
            Capture(Path.Combine(outDir, "01-tray-menu.png"));

            // メニューから設定画面を開く
            await ClickAsync(await FindAsync(AutomationElement.FromHandle(menu), language.Text("TrayMenuSettings")));
            IntPtr settings = await WaitForWindowAsync(process, firstSync);
            int settingsLeft = Width - 160 - 680;
            await PlaceWindowAsync(settings, settingsLeft, 30, 680, 1020);
            var root = AutomationElement.FromHandle(settings);

            // 同期するフォルダーの組 (1 組目の見出しが上に来るようにして、2 組目の選んだファイルまで見せる)
            await ScrollToTopAsync(root, string.Format(language.Text("SettingsFolderTitle"), 1));
            await stage.ShowSceneAsync(2, settingsLeft - 120, trayIconX: null);
            Capture(Path.Combine(outDir, "03-settings-folders.png"));

            // ファイルの形式と、上書きする前のファイル
            await ScrollToTopAsync(root, language.Text("SettingsHeaderFiles"));
            await stage.ShowSceneAsync(3, settingsLeft - 120, trayIconX: null);
            Capture(Path.Combine(outDir, "04-settings-files.png"));
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
                await process.WaitForExitAsync();
            }

            stage.Close();
        }
    }

    /// <summary>アプリの、<paramref name="except"/> でない見えているウィンドウが出るまで待つ。</summary>
    private static async Task<IntPtr> WaitForWindowAsync(Process process, IntPtr except)
    {
        for (int i = 0; i < 300; i++)
        {
            var window = Native.VisibleWindowsOf(process.Id, "WinUIDesktopWin32WindowClass").FirstOrDefault(w => w != except);
            if (window != IntPtr.Zero)
            {
                await Task.Delay(1500);
                return window;
            }

            if (process.HasExited)
                throw new InvalidOperationException($"アプリが終了しました (終了コード {process.ExitCode})。");
            await Task.Delay(100);
        }

        throw new TimeoutException("アプリのウィンドウが出ませんでした。");
    }

    /// <summary>ウィンドウを最前面にして、撮る範囲の中の位置と大きさ (論理ピクセル) にする。</summary>
    private static async Task PlaceWindowAsync(IntPtr window, int left, int top, int width, int height)
    {
        // 位置を決めてから、拡大率に合わせて大きさを決め直す (別のモニターから移ると拡大率が変わるため)
        SetPlace(1);
        await Task.Delay(800);
        double scale = Native.GetDpiForWindow(window) / 96.0;
        if (scale != 1)
            Console.Error.WriteLine($"メインのモニターの拡大率が {scale:P0} です。100% でないと、ウィンドウが撮る範囲からはみ出すことがあります。");
        SetPlace(scale);
        await Task.Delay(800);

        void SetPlace(double s)
        {
            Native.ShowWindow(window, Native.SW_RESTORE);
            Native.SetWindowPos(window, Native.HWND_TOPMOST, Stage.OriginX + left, Stage.OriginY + top,
                (int)Math.Round(width * s), (int)Math.Round(height * s), Native.SWP_SHOWWINDOW);
        }
    }

    /// <param name="textOnly">文字 (TextBlock) だけを探す (同じ名前のほかの要素と区別するため)</param>
    private static async Task<AutomationElement> FindAsync(AutomationElement root, string name, bool textOnly = false)
    {
        System.Windows.Automation.Condition condition = new PropertyCondition(AutomationElement.NameProperty, name);
        if (textOnly)
            condition = new AndCondition(condition, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text));
        for (int i = 0; i < 50; i++)
        {
            if (root.FindFirst(TreeScope.Descendants, condition) is { } element)
                return element;
            await Task.Delay(200);
        }

        throw new InvalidOperationException($"画面に「{name}」が見つかりませんでした。");
    }

    /// <summary>要素の真ん中をマウスで左クリックし、カーソルを撮る範囲の外に戻す。</summary>
    private static async Task ClickAsync(AutomationElement element)
    {
        // UI オートメーションで押すとキーボードで操作したときのフォーカスの枠が出るため、マウスで押す
        var bounds = element.Current.BoundingRectangle;
        Native.SetCursorPos((int)(bounds.Left + bounds.Width / 2), (int)(bounds.Top + bounds.Height / 2));
        await Task.Delay(200);
        Native.MouseEvent(Native.MOUSEEVENTF_LEFTDOWN, 0);
        Native.MouseEvent(Native.MOUSEEVENTF_LEFTUP, 0);
        await Task.Delay(200);
        Native.SetCursorPos(100, 100);
    }

    /// <summary>
    /// 名前が <paramref name="name"/> の要素が、設定画面のスクロールする範囲の上の端に来るように、UI オートメーションでスクロールする
    /// (下の端より先には行かない)。マウスのホイールだと、スクロールのアニメーションの途中で位置を測ってずれるため、位置を計算して動かす。
    /// </summary>
    private static async Task ScrollToTopAsync(AutomationElement root, string name)
    {
        var element = await FindAsync(root, name, textOnly: true);
        var scroller = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.IsScrollPatternAvailableProperty, true))
            ?? throw new InvalidOperationException("設定画面のスクロールする範囲が見つかりませんでした。");
        var scroll = (ScrollPattern)scroller.GetCurrentPattern(ScrollPattern.Pattern);

        // 画面の外の要素は位置が取れない (0 になる) ため、一番上から少しずつ下げて、見えるところまで動かす
        var viewport = scroller.Current.BoundingRectangle;
        double percent = 0;
        scroll.SetScrollPercent(ScrollPattern.NoScroll, percent);
        await Task.Delay(800);
        while (!IsInside(element, viewport) && percent < 100)
        {
            percent = Math.Min(100, percent + 10);
            scroll.SetScrollPercent(ScrollPattern.NoScroll, percent);
            await Task.Delay(600);
        }

        // 少し動かして 1% あたりの移動量を測り、要素の上の端がスクロールする範囲の上の端に来る位置にする
        double top = element.Current.BoundingRectangle.Top;
        double target = viewport.Top + 16;
        double step = percent < 95 ? 5 : -5;
        scroll.SetScrollPercent(ScrollPattern.NoScroll, percent + step);
        await Task.Delay(800);
        double perPercent = (top - element.Current.BoundingRectangle.Top) / step;
        if (perPercent > 0.1)
            scroll.SetScrollPercent(ScrollPattern.NoScroll, Math.Clamp(percent + (top - target) / perPercent, 0, 100));
        else
            scroll.SetScrollPercent(ScrollPattern.NoScroll, percent);
        await Task.Delay(1000);

        static bool IsInside(AutomationElement element, Rect viewport)
        {
            var bounds = element.Current.BoundingRectangle;
            return !bounds.IsEmpty && bounds.Height > 0 && bounds.Top >= viewport.Top && bounds.Bottom <= viewport.Bottom;
        }
    }

    /// <summary>
    /// トレイのアイコンを右クリックしたときと同じメッセージを、通知領域のアイコンのウィンドウ (H.NotifyIcon が作る) に送り、
    /// 開いたメニューのウィンドウを返す。
    /// </summary>
    private static async Task<IntPtr> OpenTrayMenuAsync(Process process, int x, int y)
    {
        IntPtr trayWindow = Native.WindowsOf(process.Id).FirstOrDefault(w => Native.ClassNameOf(w).StartsWith("H.NotifyIcon_", StringComparison.Ordinal));
        if (trayWindow == IntPtr.Zero)
            throw new InvalidOperationException("通知領域のアイコンのウィンドウが見つかりませんでした。");

        int screenX = Stage.OriginX + x;
        int screenY = Stage.OriginY + y;
        Native.SetCursorPos(screenX, screenY);
        Native.AllowSetForegroundWindow(process.Id);
        await Task.Delay(300);
        // H.NotifyIcon の CallbackMessageId (WM_USER)。lParam の下位がマウスのメッセージ、wParam がアイコンの位置
        var position = new IntPtr((screenY << 16) | (screenX & 0xFFFF));
        Native.PostMessage(trayWindow, 0x0400, position, new IntPtr(0x0205)); // WM_RBUTTONUP
        for (int i = 0; i < 30; i++)
        {
            await Task.Delay(100);
            if (Native.FindWindow("#32768", null) is var menu && menu != IntPtr.Zero && Native.IsWindowVisible(menu))
            {
                // メニューのフェードインが終わるのを待つ
                await Task.Delay(800);
                return menu;
            }
        }

        throw new TimeoutException("トレイのメニューが開きませんでした。");
    }

    private static void Capture(string path)
    {
        IntPtr screen = Native.GetDC(IntPtr.Zero);
        IntPtr memory = Native.CreateCompatibleDC(screen);
        IntPtr bitmap = Native.CreateCompatibleBitmap(screen, Width, Height);
        try
        {
            IntPtr old = Native.SelectObject(memory, bitmap);
            Native.BitBlt(memory, 0, 0, Width, Height, screen, Stage.OriginX, Stage.OriginY, Native.SRCCOPY | Native.CAPTUREBLT);
            Native.SelectObject(memory, old);
            var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(source, PixelFormats.Bgr24, null, 0)));
            using var stream = File.Create(path);
            encoder.Save(stream);
            Console.WriteLine(path);
        }
        finally
        {
            Native.DeleteObject(bitmap);
            Native.DeleteDC(memory);
            Native.ReleaseDC(IntPtr.Zero, screen);
        }
    }
}

/// <summary>撮る範囲に最前面で出す、背景と説明文のウィンドウ。座標は撮る範囲の左上からの物理ピクセル (1920 × 1080) で描く。</summary>
sealed class Stage : Window
{
    public const int TaskbarHeight = 48;
    public const int CanvasWidth = 1920;
    public const int CanvasHeight = 1080;

    /// <summary>撮る範囲の左上 (メインのモニターの右下の角に合わせる)。</summary>
    public static int OriginX { get; } = Native.GetSystemMetrics(0) - CanvasWidth;

    public static int OriginY { get; } = Native.GetSystemMetrics(1) - CanvasHeight;

    // アプリのアイコン (ストア版のパッケージ画像)
    private static readonly string IconPath = Path.GetFullPath(Path.Combine("src", "NoteBridge.Package", "Images", "Square44x44Logo.targetsize-256_altform-unplated.png"));

    // トレイのアイコンの色 (アプリの App.StatusIcon の「同期済み」と同じ)
    private static readonly Color TrayIconColor = Color.FromRgb(0x1B, 0x7F, 0xBF);

    private readonly ShotLanguage _language;
    private readonly Canvas _canvas = new() { Width = CanvasWidth, Height = CanvasHeight, ClipToBounds = true };

    public Stage(ShotLanguage language)
    {
        _language = language;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Content = new Viewbox { Stretch = Stretch.Fill, Child = _canvas };
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            Native.SetWindowPos(handle, Native.HWND_TOPMOST, OriginX, OriginY, CanvasWidth, CanvasHeight, Native.SWP_SHOWWINDOW);
        };
    }

    /// <summary>場面を描き直し、画面に出るまで待つ。最初の場面 (0) には、同期のしくみの図を描く。</summary>
    public async Task ShowSceneAsync(int index, double captionRight, int? trayIconX)
    {
        _canvas.Children.Clear();
        DrawBackground();
        DrawCaption(_language.Captions[index], captionRight);
        if (index == 0)
            DrawDiagram(captionRight + 60);
        if (trayIconX is { } x)
            DrawTaskbar(x);

        UpdateLayout();
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await Task.Delay(500);
    }

    private void DrawBackground()
    {
        _canvas.Children.Add(Place(new Rectangle
        {
            Width = CanvasWidth,
            Height = CanvasHeight,
            Fill = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new(Color.FromRgb(0x0B, 0x24, 0x3B), 0),
                    new(Color.FromRgb(0x0F, 0x4C, 0x75), 0.55),
                    new(Color.FromRgb(0x1B, 0x7F, 0xBF), 1),
                },
                new Point(0, 0), new Point(1, 1)),
        }, 0, 0));

        // 罫線のノート (左下から右上へ、少し傾けた紙を重ねる)
        for (int i = 0; i < 3; i++)
        {
            var sheet = new Canvas { Width = 760, Height = 980 };
            sheet.Children.Add(new Rectangle
            {
                Width = 760,
                Height = 980,
                RadiusX = 28,
                RadiusY = 28,
                Fill = new SolidColorBrush(Color.FromArgb((byte)(16 - i * 4), 0xFF, 0xFF, 0xFF)),
                Stroke = new SolidColorBrush(Color.FromArgb((byte)(40 - i * 10), 0xBF, 0xE6, 0xFF)),
                StrokeThickness = 2,
            });
            for (int line = 1; line < 16; line++)
            {
                sheet.Children.Add(Place(new Rectangle
                {
                    Width = 640,
                    Height = 2,
                    Fill = new SolidColorBrush(Color.FromArgb((byte)(26 - i * 7), 0xBF, 0xE6, 0xFF)),
                }, 60, 60 + line * 56));
            }

            sheet.RenderTransform = new RotateTransform(-12 + i * 7, 380, 490);
            _canvas.Children.Add(Place(sheet, -260 + i * 140, 420 - i * 40));
        }

        // 右上の柔らかい光
        _canvas.Children.Add(Place(new Ellipse
        {
            Width = 1350,
            Height = 1350,
            Fill = new RadialGradientBrush(Color.FromArgb(0x55, 0x4F, 0xC3, 0xF7), Color.FromArgb(0, 0x4F, 0xC3, 0xF7)),
        }, 980, -520));
    }

    private void DrawCaption(Caption caption, double right)
    {
        const double left = 128;
        double width = right - left;
        var font = new FontFamily(_language.FontFamily);
        var panel = new StackPanel { Width = width };

        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 32) };
        header.Children.Add(new Image
        {
            Source = new BitmapImage(new Uri(IconPath)),
            Width = 64,
            Height = 64,
            Margin = new Thickness(0, 0, 18, 0),
        });
        header.Children.Add(new TextBlock
        {
            Text = _language.AppName,
            FontFamily = font,
            FontSize = 34,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x9F, 0xDB, 0xFF)),
            VerticalAlignment = VerticalAlignment.Center,
        });
        panel.Children.Add(header);

        panel.Children.Add(new TextBlock
        {
            Text = caption.Title,
            FontFamily = font,
            FontSize = 66,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 90,
            Margin = new Thickness(0, 0, 0, 36),
        });
        panel.Children.Add(new Rectangle
        {
            Width = 90,
            Height = 6,
            RadiusX = 3,
            RadiusY = 3,
            Fill = new SolidColorBrush(Color.FromRgb(0x4F, 0xC3, 0xF7)),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 36),
        });
        panel.Children.Add(new TextBlock
        {
            Text = caption.Body,
            FontFamily = font,
            FontSize = 31,
            Foreground = new SolidColorBrush(Color.FromRgb(0xD6, 0xE8, 0xF5)),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 50,
        });

        panel.Measure(new Size(width, double.PositiveInfinity));
        _canvas.Children.Add(Place(panel, left, (CanvasHeight - panel.DesiredSize.Height) / 2 - 16));
    }

    /// <summary>同期のしくみの図 (Windows ⇄ Gmail ⇄ iPhone)。<paramref name="left"/> から右端までに描く。</summary>
    private void DrawDiagram(double left)
    {
        const double radius = 92;
        const double centerY = 360;
        string[] glyphs = ["\uE7F4", "\uE715", "\uE8EA"]; // パソコン、メール、携帯電話
        double step = (CanvasWidth - 90 - radius - (left + radius)) / 2;
        var iconFont = new FontFamily("Segoe Fluent Icons");
        var font = new FontFamily(_language.FontFamily);
        for (int i = 0; i < 3; i++)
        {
            double centerX = left + radius + step * i;
            _canvas.Children.Add(Place(new Ellipse
            {
                Width = radius * 2,
                Height = radius * 2,
                Fill = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
                Stroke = new SolidColorBrush(Color.FromArgb(0x90, 0xBF, 0xE6, 0xFF)),
                StrokeThickness = 3,
            }, centerX - radius, centerY - radius));
            AddCentered(new TextBlock { Text = glyphs[i], FontFamily = iconFont, FontSize = 76, Foreground = Brushes.White }, centerX, centerY);

            var lines = _language.DiagramLabels[i].Split('\n');
            var label = new StackPanel { Width = step + 40 };
            label.Children.Add(new TextBlock
            {
                Text = lines[0],
                FontFamily = font,
                FontSize = 34,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                TextAlignment = TextAlignment.Center,
            });
            label.Children.Add(new TextBlock
            {
                Text = lines[1],
                FontFamily = font,
                FontSize = 26,
                Foreground = new SolidColorBrush(Color.FromRgb(0xD6, 0xE8, 0xF5)),
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 6, 0, 0),
            });
            label.Measure(new Size(step + 40, double.PositiveInfinity));
            _canvas.Children.Add(Place(label, centerX - (step + 40) / 2, centerY + radius + 24));

            if (i < 2)
            {
                // 双方向の矢印
                AddCentered(new TextBlock
                {
                    Text = "\uE8AB",
                    FontFamily = iconFont,
                    FontSize = 54,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x4F, 0xC3, 0xF7)),
                }, centerX + step / 2, centerY);
            }
        }

        void AddCentered(FrameworkElement element, double x, double y)
        {
            element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _canvas.Children.Add(Place(element, x - element.DesiredSize.Width / 2, y - element.DesiredSize.Height / 2));
        }
    }

    /// <summary>画面の下のタスクバー (右端の通知領域だけ)。<paramref name="iconX"/> にアプリのトレイのアイコンを置く。</summary>
    private void DrawTaskbar(int iconX)
    {
        _canvas.Children.Add(Place(new Rectangle
        {
            Width = CanvasWidth,
            Height = TaskbarHeight,
            Fill = new SolidColorBrush(Color.FromArgb(0xF0, 0x1C, 0x1C, 0x1C)),
        }, 0, CanvasHeight - TaskbarHeight));
        _canvas.Children.Add(Place(new Rectangle { Width = CanvasWidth, Height = 1, Fill = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)) },
            0, CanvasHeight - TaskbarHeight));

        double centerY = CanvasHeight - TaskbarHeight / 2.0;
        var iconFont = new FontFamily("Segoe Fluent Icons");

        // アプリのアイコン (メニューを開いているので、押されたときの背景を付ける)。
        // トレイのアイコンは、アプリが同期の状態に合わせて描くもの (同期済みは青に白い N) と同じにする
        _canvas.Children.Add(Place(new Rectangle
        {
            Width = 40,
            Height = 40,
            RadiusX = 4,
            RadiusY = 4,
            Fill = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)),
        }, iconX - 20, centerY - 20));
        var icon = new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(TrayIconColor),
            Child = new TextBlock
            {
                Text = "N",
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        _canvas.Children.Add(Place(icon, iconX - 10, centerY - 10));

        AddGlyph("\uE70E", iconX - 52); // 隠れているアイコンを表示 (^)
        AddGlyph("\uE701", iconX + 52); // Wi-Fi
        AddGlyph("\uE767", iconX + 94); // 音量
        AddGlyph("\uE83F", iconX + 136); // バッテリー

        void AddGlyph(string glyph, double x)
        {
            var text = new TextBlock { Text = glyph, FontFamily = iconFont, FontSize = 18, Foreground = Brushes.White };
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _canvas.Children.Add(Place(text, x - text.DesiredSize.Width / 2, centerY - text.DesiredSize.Height / 2));
        }
    }

    private static UIElement Place(UIElement element, double left, double top)
    {
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top);
        return element;
    }
}

static class Native
{
    public const int SW_RESTORE = 9;
    public const uint SWP_SHOWWINDOW = 0x0040;
    public const int SRCCOPY = 0x00CC0020;
    public const int CAPTUREBLT = 0x40000000;
    public static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_MESSAGE = new(-3);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string? className, string? windowName);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string? className, string? windowName);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] public static extern bool BitBlt(IntPtr dest, int x, int y, int width, int height, IntPtr source, int sx, int sy, int rop);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, int data, UIntPtr extra);

    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    public const uint MOUSEEVENTF_LEFTUP = 0x0004;

    public static void MouseEvent(uint flags, int data) => mouse_event(flags, 0, 0, data, UIntPtr.Zero);

    public static string ClassNameOf(IntPtr hwnd)
    {
        var name = new StringBuilder(256);
        GetClassName(hwnd, name, name.Capacity);
        return name.ToString();
    }

    /// <summary>プロセスのウィンドウ (トップレベルとメッセージ専用)。</summary>
    public static List<IntPtr> WindowsOf(int processId)
    {
        var windows = new List<IntPtr>();
        EnumWindows((hwnd, _) =>
        {
            if (GetWindowThreadProcessId(hwnd, out int pid) != 0 && pid == processId)
                windows.Add(hwnd);
            return true;
        }, IntPtr.Zero);

        for (IntPtr child = FindWindowEx(HWND_MESSAGE, IntPtr.Zero, null, null);
             child != IntPtr.Zero;
             child = FindWindowEx(HWND_MESSAGE, child, null, null))
        {
            if (GetWindowThreadProcessId(child, out int pid) != 0 && pid == processId)
                windows.Add(child);
        }

        return windows;
    }

    /// <summary>プロセスの、見えているトップレベルのウィンドウのうち、クラス名が <paramref name="className"/> のもの。</summary>
    public static IEnumerable<IntPtr> VisibleWindowsOf(int processId, string className) =>
        WindowsOf(processId).Where(w => IsWindowVisible(w) && ClassNameOf(w) == className);
}
