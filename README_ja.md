# メモブリッジ（NoteBridge）

[English](README.md) | 日本語

Windows のテキストファイル (`.txt` / `.md`) と iPhone の「メモ」アプリを双方向に同期する、タスクトレイ常駐アプリです。英語名は NoteBridge で、アプリを英語で表示しているときは、この名前で表示されます。

iPhone のメモを Gmail アカウントの「メモ」に保存し、Gmail の IMAP 上のメモを読み書きして、Windows の同期フォルダーと突き合わせます。iCloud のメモは対象外です。

トレイアプリの画面は日本語と英語に対応しています (既定では、Windows の表示言語が日本語なら日本語、それ以外は英語)。CLI とログは日本語です。

要件と設計は [docs/NoteBridge_開発指示書.md](docs/NoteBridge_開発指示書.md) を参照してください。

## 文書

| 文書 | 内容 |
|---|---|
| [使い方ガイド](docs/UserGuide_ja.md) | 利用者向けの使い方と、困ったときの対処 |
| [リリースノート](docs/ReleaseNotes_ja.md) | バージョンごとの変更点 |
| [プライバシーポリシー](docs/PrivacyPolicy.md) | 扱う情報と保存先 |
| [ビルド方法](docs/BuildGuide.md) | アプリ名、バージョンの上げ方、リリースノート、ライセンス表示とアイコンの作り直し、ストア版のパッケージ |
| [開発指示書](docs/NoteBridge_開発指示書.md) | 要件と設計 |
| [メモの形式](docs/note-format.md) | 実データで確かめたメモの IMAP 形式と、iPhone の挙動 |

## 構成

| プロジェクト | 内容 |
|---|---|
| `src/NoteBridge.Core` | 同期ロジック (UI に依存しない)。`Sync` / `Notes` / `Conversion` / `Local` / `State` / `Services` |
| `src/NoteBridge.Cli` | フェーズ 0〜2 で使う CLI (`notebridge dump` / `sync --once [--dry-run]` / `watch`) |
| `src/NoteBridge.App` | WinUI 3 のトレイ常駐アプリ (フェーズ 3) |
| `src/NoteBridge.Package` | ストア版のパッケージ (MSIX) のプロジェクト (フェーズ 4。Visual Studio でビルドする) |
| `tests/NoteBridge.Core.Tests` | Core の単体テスト (xUnit + FluentAssertions) |
| `tests/NoteBridge.App.Tests` | トレイアプリの単体テスト (画面を出さずに確かめられる `Services` だけ) |
| `tools/notices` | ライセンス表示 (`ThirdPartyNotices.txt`) を作るスクリプト |
| `tools/icon` | exe のアイコンとストア版のパッケージ画像を作るスクリプトと元画像 |
| `tools/StoreScreenshots` | ストア登録情報のスクリーンショットを作るスクリプト (`docs/BuildGuide.md`) |

## ビルドとテスト

.NET 10 SDK が必要です。

```powershell
dotnet build src/NoteBridge.Cli
dotnet build src/NoteBridge.App -p:Platform=x64
dotnet test tests/NoteBridge.Core.Tests
dotnet test tests/NoteBridge.App.Tests -p:Platform=x64
```

- ソリューション (`NoteBridge.slnx`) には、Visual Studio の MSBuild でしかビルドできないストア版のパッケージのプロジェクト (`src/NoteBridge.Package`) があるため、`dotnet` ではプロジェクトごとにビルドします。Visual Studio ではソリューションのままビルドできます
- トレイアプリ (`NoteBridge.App`) とそのテストは、ソリューションのプラットフォームが Any CPU のときは x64 でビルドします
- 実際の IMAP に接続するテストには `[ImapFact]` と `[Trait("Category", "Imap")]` を付けています。ふだんはスキップし、環境変数 `NOTEBRIDGE_TEST_IMAP` が `1` のときだけ動きます。テスト専用の IMAP フォルダー `Notes/NoteBridgeTest` を Gmail に作ってから、手動で実行します
  - 書き込むのはテスト専用フォルダー `Notes/NoteBridgeTest` だけです
  - アドレスは環境変数 `NOTEBRIDGE_TEST_USER` (または settings.json の `Imap.UserName`)、アプリパスワードは資格情報マネージャーに保存したものを使います

  ```powershell
  $env:NOTEBRIDGE_TEST_IMAP = "1"
  $env:NOTEBRIDGE_TEST_USER = "xxxx@gmail.com"
  dotnet test tests/NoteBridge.Core.Tests --filter "Category=Imap" --logger "console;verbosity=detailed"
  ```

## アプリパスワード

Gmail のアプリパスワードは、Windows の資格情報マネージャー (「Windows 資格情報」の汎用資格情報、名前は `NoteBridge:imap:<アドレス>@imap.gmail.com`) に保存します。CLI とトレイアプリで同じものを使います。ソースコード、設定ファイル、ログには書きません。

- 保存していない状態で IMAP に接続するコマンドを実行すると、入力を求められます (画面には表示されません)。認証できたら保存します
- 入れ直すときは `notebridge credential set`、消すときは `notebridge credential remove` を使います

## フェーズ 0: メモの IMAP 形式の確認

IMAP には書き込みません。フォルダーは読み取り専用 (EXAMINE) で開き、本文は既読にしない形 (`BODY.PEEK[]`) で取ります。

1. iPhone の 設定 → アプリ → メール → メールアカウント → Gmail で「メモ」をオンにし、Gmail の Web 画面で `Notes` の下に入れ子のラベル `NoteBridgeTest` を作り (iPhone のメモアプリでは Gmail の下にフォルダーを作れない)、メモアプリでテスト用のメモを入れる
2. フォルダーの名前と属性を確かめる (`xxxx@gmail.com` は Gmail のアドレスに置き換える)

   ```powershell
   notebridge dump --list-folders --user xxxx@gmail.com
   ```

3. テスト用のフォルダーを出力する。`--trace-versions` を付けると、出力したメモの UUID で「すべてのメール」と「ゴミ箱」も検索し、一致したメッセージ (古い版など) だけを出力する。フォルダーに無いメモ (iPhone で削除したメモなど) は `--uuid` で UUID を指定して検索する

   ```powershell
   notebridge dump --folder Notes/NoteBridgeTest --trace-versions --user xxxx@gmail.com
   ```

   リポジトリのフォルダーで実行するときは、`notebridge` の代わりに `dotnet run --project src/NoteBridge.Cli --` を使います。

   出力先は `%LOCALAPPDATA%\NoteBridge\dump\<フォルダー名>\<日時>\` です (`--out` で変えられます)。メールアドレスとメモの本文が入るので、リポジトリには入れません。

`--user` を省くと、`%LOCALAPPDATA%\NoteBridge\settings.json` の `Imap.UserName` を使います。

確認した形式は [docs/note-format.md](docs/note-format.md) にまとめています。

## フェーズ 2: CLI での同期

1. 同期するフォルダーを作り、`%LOCALAPPDATA%\NoteBridge\settings.json` を書く (項目は開発指示書の 8 章。書いていない項目は既定値になる)

   ```json
   {
     "Folders": [
       { "LocalFolder": "C:\\Users\\<user>\\Documents\\NoteBridgeTest", "ImapFolder": "Notes/NoteBridgeTest" }
     ],
     "Imap": { "UserName": "xxxx@gmail.com" }
   }
   ```

   - `Folders` には「ローカルのフォルダー ⇔ メモのフォルダー」の組を 5 組まで書けます。組ごとに `"AllFiles": false, "Files": ["TODO.txt"]` と書くと、選んだファイルだけを同期します (iPhone で作ったメモからはファイルを作りません)
   - OneDrive などの同期フォルダーの中は避けてください (別のアプリもファイルを書き換えるため)
   - メモのフォルダー (`ImapFolder`) には、iPhone のメモアプリで Gmail アカウントの下に作ったフォルダー (`Notes/<フォルダー名>`) を指定します。`INBOX` と `[Gmail]` の下は指定できません
   - 前の形式 (`LocalFolder` と `Imap.Folder` の 1 組) の設定ファイルも、そのまま読めます
2. 何をするかを確かめる (何も書き込みません)

   ```powershell
   notebridge sync --once --dry-run
   ```

3. 初回の同期をする。することを表示するので、確かめて `y` と答えると同期します

   ```powershell
   notebridge sync --once
   ```

4. 監視と定期同期を続ける (Ctrl+C で止める)。保存を検知すると、`DebounceMilliseconds` (既定 2 秒) 待ってから同期します。iPhone 側の変更は `PollIntervalSeconds` (既定 60 秒) ごとの定期同期で取り込みます。`UseImapIdle` がオン (既定) のときは、別の IMAP の接続で IMAP IDLE でも待ち、iPhone の変更はふつう 10 秒ほどで Windows に届きます

   ```powershell
   notebridge watch
   ```

- 状態 DB は、組ごとに `%LOCALAPPDATA%\NoteBridge\state\` に置きます。名前は同期対象 (フォルダーと IMAP のアドレス・フォルダー) から決めるので、settings.json の組のフォルダーを変えると、その組は初回の同期からやり直します (`watch` は、初回の同期がまだの組があると始めません)。前の形式の `state.db` は、同じ同期対象の組があれば、その組の場所へ移します
- 保存の検知と IMAP IDLE の知らせでは、その組だけを同期します。定期同期はすべての組を同期します
- 同期は CLI とトレイアプリをあわせて 1 つしか動きません
- ログは `%LOCALAPPDATA%\NoteBridge\logs\` に出します (メモの本文とパスワードは出しません)

## フェーズ 3: トレイ常駐アプリ

アプリ (`src/NoteBridge.App`) を起動すると、タスクトレイにアイコンを出して同期を続けます。ウィンドウは設定画面と、初回の同期の確認だけです。

動かすときは、Visual Studio で `src/NoteBridge.Package` をデバッグ実行します ([ビルド方法](docs/BuildGuide.md) の「Visual Studio で動かす」)。

- アイコンの色で状態を表します: 青 (同期済み)、緑 (同期中)、赤 (エラー)、灰 (一時停止・停止)。アイコンにマウスを載せると、最後に同期した時刻やエラーの内容が出ます
- アイコンをクリックするとメニューが出ます: 今すぐ同期 / 一時停止・再開 / 同期フォルダーを開く / 設定 / ログを開く / 終了
- 設定が無いとき (はじめて起動したとき) は、設定画面が開きます。アプリパスワードを入れて「接続テスト」をすると、メモのフォルダーを一覧から選べます。「新しいフォルダー...」で、Gmail の `Notes` の下にメモのフォルダーを作れます。アプリパスワードは、認証できたときだけ資格情報マネージャーに保存します
- 設定画面の「同期するフォルダー」で、ローカルのフォルダーとメモのフォルダーの組を 5 組まで足せます。組ごとに「選んだファイルだけ同期する」を選ぶと、フォルダーにあるファイルの一覧から、同期するファイルをチェックで選べます
- 初回の同期は、することの一覧を出して確認を取ってから同期します
- 組を足したり、組のフォルダーを変えたりすると、その組は初回の同期からやり直します。初回の同期を取りやめた組は同期せず、ほかの組の同期を続けます (「今すぐ同期」で確認し直せます)
- 組が 2 つ以上あるときは、「同期フォルダーを開く」で開くフォルダーを選べます
- 競合したとき、認証に失敗したとき、読み取り専用のメモを見つけたとき、ファイルの文字コードを UTF-8 に変えたとき、対応していない文字コードのファイルを見つけたときは、通知で知らせます
- 設定画面の「外観」で、テーマを「Windows の設定に合わせる」「ライト」「ダーク」から選べます
- 設定画面の「言語 (Language)」で、表示の言語を「Windows の設定に合わせる」「日本語」「English」から選べます。保存したあと、アプリを起動し直すと切り替わります (「今すぐ再起動」で、保存してすぐに起動し直せます)。競合ファイルの名前もこれに合わせます (英語では `(iPhone conflict yyyy-MM-dd HHmm)`)
- 「Windows にサインインしたら起動する」をオンにすると、パッケージの StartupTask で登録します
- CLI の sync / watch と同時には同期しません。片方を止めてから使ってください
- ログは、データのフォルダー (フェーズ 4) の `logs\app-<日付>.log` に出します
- 設定画面の一番下の「アプリの情報」から、「このアプリについて」(バージョン)、「ライセンス情報」、「使い方」(使い方ガイド)、「リリースノート」、「ほかのアプリ」(開発者のほかのアプリ)、「アプリを評価する」(Microsoft Store の評価とレビューの画面) を開けます

設定の項目や困ったときの対処は [使い方ガイド](docs/UserGuide_ja.md) にまとめています。

## フェーズ 4: ストア版のパッケージ

メモブリッジは Microsoft Store だけで配布します。
ストア版のパッケージ (MSIX) は `src/NoteBridge.Package` の wapproj で作ります (Visual Studio の MSBuild が必要です)。

- 設定・状態 DB・ログは、パッケージ専用のフォルダー (`%LOCALAPPDATA%\Packages\<パッケージ ファミリー名>\LocalState`) に置きます。CLI の `%LOCALAPPDATA%\NoteBridge` とは共有しません
- 「Windows にサインインしたら起動する」は、パッケージの StartupTask で登録します
- Windows App SDK はストアのフレームワーク パッケージを使い、.NET のランタイムは同梱します

作り方とストアへの提出のしかたは [ビルド方法](docs/BuildGuide.md) の「ストア版のパッケージ」にあります。

## 進み具合

- [x] フェーズ 0: Apple メモの IMAP 形式の実地確認 (読み取りのみ。結果は `docs/note-format.md` にまとめる)
- [x] フェーズ 1: Core の単体実装
- [x] フェーズ 2: CLI での同期
- [x] フェーズ 3: トレイ常駐アプリ
- [x] フェーズ 4 (任意)
  - [x] IMAP IDLE による即時反映
  - [x] 複数のフォルダーと、選んだファイルだけの同期 (サブフォルダー対応の代わり)
  - [x] ~~Gmail の OAuth2 対応~~ (対応しないことにした。理由は開発指示書の 9 章)
  - [x] MSIX パッケージ化 (Microsoft Store で配布)

## 制約

- 扱えるのはプレーンテキストだけです。画像・添付・チェックリスト・表を含むメモは読み取り専用として扱い、上書きしません
- iPhone はメモの編集中に数秒ごとに新しい版を保存し、古い版はラベルを外すだけなので、古い版が Gmail の「すべてのメール」に溜まっていきます。iPhone で削除したメモも同じです。Gmail の設定では防げず、NoteBridge も同期するフォルダーの外には触れないため、片付けません (NoteBridge がメモを更新したときの古い版は、ゴミ箱へ移します)
- Gmail は iOS でプッシュに対応していないため、iPhone 側への反映は「データの取得方法」の設定に従うか、メモアプリを開いたときになります
