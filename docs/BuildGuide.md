# ビルド方法

ビルドとテストのコマンドは、[README_ja.md](../README_ja.md) の「ビルドとテスト」にあります。
ここには、リリースのときやパッケージを更新したときにする作業を書きます。

## アプリ名（日本語名と英語名）

アプリ名は、アプリの表示言語が日本語の場合は **メモブリッジ**、英語の場合は **NoteBridge** です。
名前を変えるときは、次のところをそろえます。

| 表示される場所 | 名前を決めているところ | 言語の選び方 |
| --- | --- | --- |
| スタートメニュー、タスクバー、設定のアプリ一覧、スタートアップ アプリ | `src\NoteBridge.Package\Strings\<言語>\Resources.resw` の `AppDisplayName` | Windows の言語の設定。日本語が無い場合は、既定の言語（en-US）の名前 |
| ウィンドウのタイトル、トレイアイコンのツールチップ、メッセージボックスのタイトルと文章、「このアプリについて」 | `src\NoteBridge.Core\Services\AppDisplayName.cs` | アプリの表示言語（設定の Language で決めた `CultureInfo.CurrentUICulture`）が日本語かどうか |
| ライセンス表示（`ThirdPartyNotices.txt`）の中の名前 | `tools\notices\build-notices.sh` | 常に日本語名 |

- `Package.appxmanifest` の `DisplayName` と `Description` は、`ms-resource:AppDisplayName` のように
  リソースを参照しています。マニフェストに名前を直接書かないでください。
- パッケージの既定の言語（wapproj の `DefaultLanguage`）は `en-US` です。
  日本語と英語以外の言語では、既定の言語の名前（NoteBridge）が使われます。
- データの保存先のフォルダー名（`%LOCALAPPDATA%\NoteBridge`）、資格情報マネージャーの名前（`NoteBridge:imap:...`）、
  Mutex やスタートアップの登録の名前（StartupTask の `NoteBridgeStartup` も）、exe の名前、パッケージ名などの識別子は、英語名のまま変えません。
  変えると、既存の設定やデータを読めなくなります。

### Partner Center での名前の予約

パッケージに入れた名前は、言語ごとに Partner Center で予約済みの名前である必要があります。
予約していない名前があると、パッケージのアップロードでエラーになります。

1. Partner Center のアプリの **製品管理** → **アプリ名の管理** で、
   `メモブリッジ` と `NoteBridge` の両方を予約します。
2. Visual Studio でパッケージのプロジェクト（`NoteBridge.Package`）を右クリックし、
   **公開** → **アプリケーションをストアと関連付ける** を選びます（予約を足したときは、やり直します）。
   `Package.StoreAssociation.xml` の予約済みの名前の一覧が更新されます。
   - 関連付けのあとに `Package.appxmanifest` の `DisplayName` が書き換わっていたら、
     `ms-resource:AppDisplayName` に戻します。
3. 申請の **ストア登録情報** で、言語ごとの **製品名** を選びます（日本語はメモブリッジ、英語は NoteBridge）。
   英語の登録情報を用意しない場合は、**言語の追加と削除** で英語を外せます。

## 画面の文字列（日本語と英語）

トレイアプリの画面・通知・メッセージの文字列は、resx ファイルに英語と日本語を並べて置いています。
英語がニュートラル（日本語以外のときに使う言語）で、日本語は `.ja.resx` です。

| ファイル | 内容 | 使うクラス |
| --- | --- | --- |
| `src\NoteBridge.App\Resources\Strings.resx`、`Strings.ja.resx` | メニュー、設定画面、初回の同期の画面、通知、状態の表示、メッセージボックス | `NoteBridge.App.Resources.Strings` |
| `src\NoteBridge.Core\Resources\Strings.resx`、`Strings.ja.resx` | Core が返す文字列（設定の誤り、接続のエラー、同期ですることの説明、競合ファイルと無題のファイルの名前、「このアプリについて」の本文） | `NoteBridge.Core.Resources.Strings` |

- `Strings` クラスは、ビルドのときに resx から作られます（csproj の `EmbeddedResource` の `StronglyTyped...`）。リポジトリにはありません。
- XAML からは `{x:Bind res:Strings.キー}`（`xmlns:res="using:NoteBridge.App.Resources"`）で使います。
  WinUI の XAML のコンパイルは、ふつうは resx から `Strings` クラスを作るより先に動くため、
  `NoteBridge.App.csproj` の `GenerateStringsBeforeXaml` ターゲットで、先に作るようにしています。
- 表示言語は、起動したとき（App のコンストラクター）に `AppAppearanceApplier.ApplyLanguage`（`src\NoteBridge.App\Services\AppAppearanceApplier.cs`）で決め、
  その中で `AppLanguage.Apply`（`src\NoteBridge.Core\Services\AppLanguage.cs`）を呼びます。
  設定で言語を変えても、起動し直すまでは切り替えません（StoreReleaseKit の「外観と表示の言語」）。
  設定ファイルの `Language` は前の版と同じ `auto` / `ja` / `en` で、`AppAppearance` の言語タグ（`ja-JP` / `en-US`）とは
  `AppLanguage.ToLanguageTag` / `FromLanguageTag` で行き来します。テーマは設定ファイルの `Theme`（`light` / `dark` / 空）です。
  `CultureInfo.CurrentUICulture` は非同期の処理の中で変えると、そこを抜けたときに元に戻るため、
  文字列の言語は App と Core の `Strings.Culture`（どこからでも同じ値）に設定しています。
  アプリ名（`AppDisplayName.GetCurrent`）も、Core の `Strings.Culture` で選びます。
  CLI は日本語に固定しています。ログは日本語のまま、resx を使わずにコードに書いています。

文字列を足すときは、次のようにします。

1. `Strings.resx`（英語）と `Strings.ja.resx`（日本語）の両方に、同じキーで足します。
   `{0}` などのプレースホルダーは、両方で同じものを使います。意味がわかりにくいときは `comment` に書きます。
2. ビルドすると、`Strings.キー` で使えるようになります。
3. テストで、両方のキーとプレースホルダーがそろっているかを確かめます
   （App は `tests\NoteBridge.App.Tests\Resources\StringsTests.cs`、Core は `tests\NoteBridge.Core.Tests\Services\AppLanguageTests.cs`）。

- 競合ファイルの名前（`FileNameConflict`）を変えるときは、`FileNameGenerator` の `ConflictPattern` も合わせます。
  前の名前の競合ファイルも見分けられるよう、古い形は消さずに残します。
- Core のテストは、PC の表示言語によらず日本語で動かします（`tests\NoteBridge.Core.Tests\TestCulture.cs`）。
  英語の文字列を確かめるテストでは `using var _ = TestCulture.Use("en-US");` で切り替えます。

## バージョンの上げ方

「このアプリについて」に表示するバージョンは、`src\NoteBridge.Package\Package.appxmanifest` の `Identity` の `Version`（例: `1.1.0.0`）です。
リリースのときは、ここと `src\NoteBridge.App\NoteBridge.App.csproj` の `<Version>`（例: `1.1.0`。exe のプロパティに出ます）を、同じバージョンに上げます。

- 画面では、4 つ目の数字が 0 のときは省いて `1.1.0` のように表示します。
- ストアに提出するパッケージは、4 つ目の数字（リビジョン）を 0 にする必要があります
  （パッケージを作るたびに増えないよう、wapproj の `AppxAutoIncrementPackageRevision` を `False` にしています）。
- **バージョンを上げた変更をコミットしてから**パッケージを作り、ストアで公開したら、パッケージを作ったコミットにタグ（例: `1.2.0`）を付けます。
  パッケージの DLL には、作ったときのコミットが記録されます（`InformationalVersion` の `+` のあと）。タグを付ける前に、同じコミットかを確かめます。
  （タグ `1.1.0` は、バージョンの変更をコミットする前にパッケージを作ったので、指しているコミットのバージョンは 1.0.0 のままです。配布したコードとは合っているので、動かしません）

## リリースノート

バージョンごとの変更点は、[ReleaseNotes_ja.md](ReleaseNotes_ja.md)（日本語）と [ReleaseNotes.md](ReleaseNotes.md)（英語）に書きます。
アプリの「リリースノート」で利用者が見るページと、Microsoft Store の「このバージョンの新機能」（listingData の `ReleaseNotes`）の文面を兼ねています。

- 新しいバージョンを上に足し、日本語と英語の両方を同じ内容にします。
- バージョンの見出しの下の本文は、GitHub のページでコピーボタンが出るように、バージョンごとに 1 つのコードブロック（` ```text `）に入れます。
- ストアには、コードブロックの中の本文を、そのまま貼り付けます。1,500 文字までです。
  ストアでは Markdown が効かないため、本文には箇条書き（`- `）のほかの記法（太字、リンク、見出しなど）を使いません。
- 配布済みのアプリも `master` のファイルを開きます。ファイルの名前と場所は変えません。
  プッシュするとすぐに利用者に見えるため、次のバージョンの節は、提出の準備のときに足します。

## ライセンス表示の更新

「ライセンス情報」ボタンで開く `src\NoteBridge.App\ThirdPartyNotices.txt` は、
アプリと一緒に配布するソフトウェアのライセンスを、原文のまま並べたものです。
NuGet パッケージを追加・更新したときは、このファイルも更新してください。

ファイルは `tools\notices\build-notices.sh` で作ります。

1. スクリプトに書いてあるパッケージのバージョン（フォルダー名と、冒頭の一覧・各節の見出し）を、
   使っているバージョンに書き換えます。パッケージを追加したときは、節も追加します。
   配布物に入るパッケージは、ビルドした `bin` フォルダーの DLL の一覧か、
   `src\NoteBridge.App\obj\project.assets.json` で確かめます（直接参照していない依存先も対象です）。
2. 一度ビルドして、NuGet のキャッシュにパッケージを取得しておきます。
3. Git Bash で、リポジトリのフォルダーから次を実行します。
   `src\NoteBridge.App\ThirdPartyNotices.txt` が上書きされます。

   ```bash
   bash tools/notices/build-notices.sh
   ```

各節の取り出し元は次のとおりです。

- 各節の内容は、`%USERPROFILE%\.nuget\packages\<パッケージ名>\<バージョン>\` にある
  `LICENSE.txt`、`NOTICE.txt`、`ThirdPartyNotices.txt`、`THIRD-PARTY-NOTICES.TXT` などから取っています。
  - .NET のライブラリの節は `system.drawing.common` の `LICENSE.TXT`、付録は `microsoft.extensions.logging` と `system.drawing.common` の `THIRD-PARTY-NOTICES.TXT` です。
  - Windows App SDK の付録は `microsoft.windowsappsdk.base` の `NOTICE.txt`（WinUI と Runtime の `NOTICE.txt` の内容も含む）です。
  - Windows ML の付録は `microsoft.windows.ai.machinelearning` の `ThirdPartyNotices.txt` です。
- パッケージにライセンスファイルが無い MailKit、MimeKit、AngleSharp、Serilog、H.NotifyIcon、Microsoft.Data.Sqlite、SQLitePCLRaw は、
  それぞれのリポジトリ（jstedfast/MailKit、jstedfast/MimeKit、AngleSharp/AngleSharp、serilog/serilog、HavenDV/H.NotifyIcon、dotnet/efcore、ericsink/SQLitePCL.raw）の LICENSE を
  `tools\notices\licenses` に置いて、そこから取っています。
- ストア版は .NET のランタイムを同梱する（自己完結型。発行プロファイルの `SelfContained`）ため、「.NET 10（.NET ランタイム）」の節と付録 F があります。
  取り出し元は `microsoft.netcore.app.runtime.win-x64` の `LICENSE.TXT` と `THIRD-PARTY-NOTICES.TXT` です。
  バージョンは、ストア版のパッケージを作ったときの `src\NoteBridge.App\bin\win-x64\publish\NoteBridge.deps.json` の
  `runtimepack.Microsoft.NETCore.App.Runtime.win-x64` で確かめます（.NET SDK を更新すると変わります）。
- ストア版は Windows App SDK をストアのフレームワーク パッケージ（`Microsoft.WindowsAppRuntime.2`）から使い、パッケージには入れていません。
  パッケージなしのビルド（テストとスクリーンショットの作成用）には入るため、Windows App SDK と Windows ML の節は残しています。

## アイコンとパッケージ画像の作り直し

exe とウィンドウのアイコン（`src\NoteBridge.App\Assets\NoteBridge.ico`。csproj の `ApplicationIcon` で指定）と、
ストア版のパッケージ画像（`src\NoteBridge.Package\Images` の 67 枚）は、
元画像 `tools\icon\icon-source.png`（白い背景に青い円と「N」、1024px）から、`tools\icon` のスクリプトで作っています。
どちらも System.Drawing を使うため、Windows PowerShell 5.1（`powershell`）で実行します。

1. 元画像を描き直すときは、次を実行します。`tools\icon\icon-source.png` が上書きされます。
   ほかの画像に差し替えるときは、この手順は飛ばして、画像を `tools\icon\icon-source.png` に置きます。

   ```powershell
   powershell -ExecutionPolicy Bypass -File tools\icon\build-icon-source.ps1
   ```

2. 元画像から、透明背景の円形の画像（1024px）と ico を作ります。
   出力先には、作業用のフォルダーを指定します。

   ```powershell
   powershell -ExecutionPolicy Bypass -File tools\icon\build-icon.ps1 -OutDir $env:TEMP\NoteBridgeIcon
   ```

   - `icon-master-1024.png`: 透明背景の円形の画像（ストア版のパッケージ画像を作るときに使います）
   - `NoteBridge.ico`: 16〜256px の 10 サイズを含む ico
   - `preview-small.png`、`preview-large.png`: 確認用のプレビュー
3. `NoteBridge.ico` を、`src\NoteBridge.App\Assets\NoteBridge.ico` に上書きコピーします。
4. パッケージ画像を作ります。`src\NoteBridge.Package\Images` の 67 枚が上書きされます。

   ```powershell
   powershell -ExecutionPolicy Bypass -File tools\icon\build-package-images.ps1 -MasterPath $env:TEMP\NoteBridgeIcon\icon-master-1024.png -PreviewPath $env:TEMP\NoteBridgeIcon\preview-package.png
   ```

- 元画像の円の中心と横・縦の半径は、`build-icon.ps1` の引数（`-Cx`、`-Cy`、`-Rx`、`-Ry`）で指定します。
  既定値は `build-icon-source.ps1` で描いた画像のもの（中心 512, 512、半径 440）です。元画像を差し替えるときは、これも合わせて変えます。
- トレイのアイコン（状態ごとの色の丸）は、ico ではなく `App.xaml.cs` の `StatusIcon` で描いています。
- 画像の種類や大きさを変えたときは、`Package.appxmanifest` の指定も合わせて確認してください。

## ストア版のパッケージ

メモブリッジは Microsoft Store だけで配布します（開発指示書 9 章のフェーズ 4）。
ストア版のパッケージ（MSIX）は、`src\NoteBridge.Package\NoteBridge.Package.wapproj` で作ります。
wapproj は Visual Studio の MSBuild が必要で、`dotnet build` ではビルドできません
（そのため、README のビルドとテストのコマンドは、ソリューションではなくプロジェクトごとに指定しています）。

### 作りのあらまし

| ファイル | 役割 |
| --- | --- |
| `src\NoteBridge.Package\Package.appxmanifest` | パッケージの名前・発行元・バージョン、表示名（`ms-resource:`）、StartupTask、権限（`runFullTrust` だけ） |
| `src\NoteBridge.Package\Strings\<言語>\Resources.resw` | スタートメニューなどに出る表示名と説明（日本語と英語） |
| `src\NoteBridge.Package\Images` | パッケージ画像（「アイコンとパッケージ画像の作り直し」で作る） |
| `src\NoteBridge.App\Properties\PublishProfiles\win-<プラットフォーム>.pubxml` | wapproj がアプリをビルドするときの発行プロファイル |

- アプリの csproj の既定は、テストとスクリーンショットの作成で使う、パッケージなしのビルド（`WindowsPackageType` が `None`、Windows App SDK を同梱）です。配布はしません。
  wapproj は発行プロファイル `win-*.pubxml` を付けてアプリをビルドし、そこでストア版の設定に上書きします。
  発行プロファイルは csproj の本体より後に読まれるため、csproj の値より優先されます。

  | プロパティ | ストア版の値 | 役割 |
  | --- | --- | --- |
  | `WindowsPackageType` | 空 | パッケージありで動かす（csproj の `None` を消す） |
  | `WindowsAppSDKSelfContained` | `false` | Windows App SDK はストアのフレームワーク パッケージを使い、同梱しない |
  | `SelfContained` | `true` | .NET のランタイムを同梱する（ストアには .NET 10 のフレームワーク パッケージが無い） |

- Core は wapproj から `RuntimeIdentifier` を付けてビルドされるため、Core の csproj に `RuntimeIdentifiers` を書いています。
- App と Core の csproj の `GenerateSatelliteAssembliesForCore` は、日本語のサテライト アセンブリを `al.exe` ではなくコンパイラーで作るための設定です。
  Visual Studio の MSBuild は既定で `al.exe` を使い、`al.exe` は ARM64 を知らないため、外すと ARM64 のパッケージが作れません（AL1012）。
- `*.pubxml` は `.gitignore` で無視される設定のため、発行プロファイルは `git add -f` で追加しています。

### パッケージでの動き

- **データの場所**: 設定・状態 DB・ログは、パッケージ専用のフォルダー
  `%LOCALAPPDATA%\Packages\<パッケージ ファミリー名>\LocalState` に置きます（`AppPaths.DataFolder`）。
  パッケージありのアプリが `%LOCALAPPDATA%\NoteBridge` に書くと、パッケージ専用の別の場所に振り替えられ、
  エクスプローラーで「ログを開く」と空に見えるためです。アンインストールすると消えます。
- **アプリパスワード**: 資格情報マネージャーに置き、CLI と共有します。
- **Windows の起動時に開始**: HKCU の Run キーではなく、マニフェストの StartupTask（`NoteBridgeStartup`、はじめはオフ）を使います（`StartupRegistration`）。
  利用者がタスク マネージャーなどでオフにしていると、アプリからはオンにできないため、設定画面に知らせを出します。
- CLI はストア版に入れません。CLI は `%LOCALAPPDATA%\NoteBridge` を使い、設定・状態 DB・ログはアプリと共有しません。

### Visual Studio で動かす

1. `NoteBridge.slnx` を Visual Studio で開き、`NoteBridge.Package` をスタートアップ プロジェクトにします。
2. プラットフォームを `x64` にして、デバッグ実行します。パッケージが登録され、アプリが起動します。
   - 「このアプリについて」に `Package.appxmanifest` のバージョンが出ます。
   - データは `%LOCALAPPDATA%\Packages\<パッケージ ファミリー名>\LocalState` にできます。
     ファミリー名は PowerShell の `Get-AppxPackage *NoteBridge*` の `PackageFamilyName` で確かめられます。
   - ストアと関連付けるとパッケージ名が変わるため、データの場所も変わります。

コマンドラインで作るときは、Visual Studio の MSBuild を使います（開発者用 PowerShell など）。

```powershell
msbuild src\NoteBridge.Package\NoteBridge.Package.wapproj -restore -p:Configuration=Release -p:Platform=x64 -p:AppxBundle=Never
```

`src\NoteBridge.Package\AppPackages` に msix ができます（署名していないため、そのままではインストールできません）。

### ストアに提出する

1. 「Partner Center での名前の予約」の手順で、名前を予約し、ストアと関連付けます（済んでいるので、バージョンを上げるときは要りません）。
   `Package.appxmanifest` の `Identity` の `Name` と `Publisher` が Partner Center の値に書き換わり、`Package.StoreAssociation.xml` ができます。
   wapproj に `<None Include="Package.StoreAssociation.xml" />` が足されていることを確かめ、3 つともコミットします。
2. 変更がすべてコミット済みで、バージョンが上がっていることを確かめます（「[バージョンの上げ方](#バージョンの上げ方)」）。
3. **公開** → **アプリ パッケージの作成** で、x86・x64・ARM64 のバンドル（`.msixupload`）を作ります。
   設定は wapproj に保存済みです（`AppxBundlePlatforms`、`GenerateTestArtifacts`、`AppxAutoIncrementPackageRevision`）。
4. Windows アプリ認定キットで検証し、Partner Center に提出します。手順は StoreReleaseKit の `NewAppGuide.md` にあります。
   `runFullTrust` は制限付きの権限なので、申請の「申請オプション」で使う理由（タスクトレイに常駐し、利用者が選んだフォルダーのファイルを同期するデスクトップ アプリのため）を書きます。
   審査をする人は英語で読むため、次の英文を貼り付けます（入力欄は 500 文字まで）。

   ```
   This is a desktop app (WinUI 3 / .NET 10), not a UWP app. runFullTrust is required to run its desktop executable in the MSIX package. It runs in the system tray and syncs .txt/.md files in folders the user selects with notes in the user's Gmail account over IMAP. It does not require administrator privileges.
   ```

   更新のときは、前の提出の内容が引き継がれます。権限を増やさない限り書き直しは要らないので、文が入っていて、今の動きと合っていることだけを確かめます。
   ストア登録情報のスクリーンショットは、次の節の手順で作ります。


## ストア登録情報のスクリーンショット

Partner Center のストア登録情報に載せるスクリーンショット（1920 × 1080 の PNG、日本語と英語で 4 枚ずつ）は、
`tools\StoreScreenshots\make-screenshots.cs` で作ります。
Debug でビルドしたアプリ（パッケージなし）を見本モードで起動し、
このスクリプトが描いた背景と説明文の上に、本物のウィンドウとタスクトレイのメニューを重ねて画面ごと撮ります。

リポジトリのフォルダーで、次を実行します。

```powershell
dotnet build src/NoteBridge.App -p:Platform=x64
dotnet run tools/StoreScreenshots/make-screenshots.cs
```

`artifacts\store-screenshots\ja-JP` と `en-US` に、次の 4 枚が作られます（`artifacts` はコミットしません）。
日本語の登録情報には `ja-JP`、英語の登録情報には `en-US` の画像を、番号の順に上げます。

| ファイル | 写っているもの |
| --- | --- |
| `01-tray-menu.png` | 同期のしくみの図（Windows ⇄ Gmail ⇄ iPhone）と、同期が済んだところのタスクトレイのメニュー |
| `02-first-sync.png` | 初回の同期の画面（2 組のフォルダーで、作るファイル・作るメモ・対応付けるもの） |
| `03-settings-folders.png` | 設定画面の同期するフォルダーの組（2 組目は選んだファイルだけを同期） |
| `04-settings-files.png` | 設定画面のファイルの形式（文字コード、改行、上書きする前のファイルを残す世代数）と動き |

- **見本モード**: Debug ビルドのアプリは、環境変数 `NOTEBRIDGE_SAMPLE` に見本のフォルダーを指定すると、見本モードになります（`src\NoteBridge.Core\Services\SampleMode.cs`）。
  - 設定・状態 DB・ログは、見本のフォルダーの `data` に置きます。本物の設定（`%LOCALAPPDATA%\NoteBridge` やパッケージの LocalState）と資格情報マネージャーには触れません。
  - Gmail には接続しません。見本のフォルダーの `notes.json` のメモを、メモリー上のメモの置き場所として使います（`SampleNoteStore`）。アプリパスワードは確かめず、設定画面では保存済みと表示します。
  - Release ビルド（ストア版）には入りません。
- スクリプトは、見本のフォルダーを `%TEMP%\NoteBridge.store-screenshots` に、同期するフォルダーを `C:\Notes` の下に作り、撮り終わったら消します。
  画面に個人の名前を含むパスが写らないように、`C:\Notes` にしています。`C:\Notes` がすでにあるときは、何もせずに終わります。
  アドレスは、ほかの文書と同じく `xxxx@gmail.com` にしています。
- 撮っている間（1 言語あたり 30 秒ほど）は、メインのモニターの右下 1920 × 1080 に背景のウィンドウが最前面で出て、
  マウスのカーソルが動きます。撮り終わるまで、マウスとキーボードに触らないでください。
- メインのモニターは 1920 × 1080 以上で、拡大率が 100% であることを想定しています。
- 撮る前にメモブリッジを終了しておきます。動いていると、スクリプトは何もせずに終わります。
- 日本語の Windows で撮ると、パスの `\` は英語の画面でも `¥` で表示されます（Windows の日本語のフォントの表示によるもので、英語の Windows では `\` になります）。
- 画面の見た目や文言を変えたときは、作り直してストアの画像も差し替えます。
