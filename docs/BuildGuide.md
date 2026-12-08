# ビルド方法

ビルドとテストのコマンドは、[README_ja.md](../README_ja.md) の「ビルドとテスト」にあります。
ここには、リリースのときやパッケージを更新したときにする作業を書きます。

## アプリ名（日本語名と英語名）

アプリ名は、表示言語が日本語の場合は **メモブリッジ**、それ以外の言語では **NoteBridge** です。
名前を変えるときは、次のところをそろえます。

| 表示される場所 | 名前を決めているところ | 言語の選び方 |
| --- | --- | --- |
| ウィンドウのタイトル、トレイアイコンのツールチップ、メッセージボックスのタイトル、「このアプリについて」 | `src\NoteBridge.Core\Services\AppDisplayName.cs` | 表示言語（`CultureInfo.CurrentUICulture`）が日本語かどうか |
| 日本語の文章の中の名前（「すでに起動しています」のメッセージ、ライセンス表示など） | `AppDisplayName.JAPANESE` と、`tools\notices\build-notices.sh` | 常に日本語名 |

- データの保存先のフォルダー名（`%LOCALAPPDATA%\NoteBridge`）、資格情報マネージャーの名前（`NoteBridge:imap:...`）、
  Mutex やスタートアップの登録の名前、exe の名前などの識別子は、英語名のまま変えません。
  変えると、既存の設定やデータを読めなくなります。
- ストア版のパッケージ（MSIX）を作るときは、StoreReleaseKit の README の「3.8 ストア版のパッケージ」に従って、
  スタートメニューなどに出る名前をパッケージのリソースで切り替え、この節にも書き足します。

## バージョンの上げ方

「このアプリについて」に表示するバージョンは、`src\NoteBridge.App\NoteBridge.App.csproj` の `<Version>`（例: `1.1.0`）です。
リリースのときは、ここを上げます。

- 画面では、4 つ目の数字が 0 のときは省いて `1.1.0` のように表示します。
- ストア版のパッケージを作ったら、`Package.appxmanifest` の `Identity` の `Version`（例: `1.1.0.0`）も同じバージョンにそろえます。
  ストアに提出するパッケージは、4 つ目の数字（リビジョン）を 0 にする必要があります。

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
- .NET のランタイムは配布物に入れていない（自己完結型にしていない）ため、節がありません。
  自己完結型で発行するようにしたら、StoreReleaseKit のひな形の「.NET ランタイム」の節と付録を足します。

## アイコンの作り直し

exe とウィンドウのアイコン（`src\NoteBridge.App\Assets\NoteBridge.ico`。csproj の `ApplicationIcon` で指定）は、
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

- 元画像の円の中心と横・縦の半径は、`build-icon.ps1` の引数（`-Cx`、`-Cy`、`-Rx`、`-Ry`）で指定します。
  既定値は `build-icon-source.ps1` で描いた画像のもの（中心 512, 512、半径 440）です。元画像を差し替えるときは、これも合わせて変えます。
- トレイのアイコン（状態ごとの色の丸）は、ico ではなく `App.xaml.cs` の `StatusIcon` で描いています。
- ストア版のパッケージ画像は、ストア版のパッケージを作るときに、StoreReleaseKit の `build-package-images.ps1` で作ります。
