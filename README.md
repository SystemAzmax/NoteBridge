# NoteBridge

Windows のテキストファイル (`.txt` / `.md`) と iPhone の「メモ」アプリを双方向に同期する、タスクトレイ常駐アプリです。

iPhone のメモを Gmail アカウントの「メモ」に保存し、Gmail の IMAP 上のメモを読み書きして、Windows の同期フォルダーと突き合わせます。iCloud のメモは対象外です。

要件と設計は [docs/NoteBridge_開発指示書.md](docs/NoteBridge_開発指示書.md) を参照してください。

## 構成

| プロジェクト | 内容 |
|---|---|
| `src/NoteBridge.Core` | 同期ロジック (UI に依存しない)。`Sync` / `Notes` / `Conversion` / `Local` / `State` |
| `src/NoteBridge.Cli` | フェーズ 0〜2 で使う CLI (`notebridge dump` / `sync --once [--dry-run]` / `watch`) |
| `src/NoteBridge.App` | WinUI 3 のトレイ常駐アプリ (フェーズ 3) |
| `tests/NoteBridge.Core.Tests` | Core の単体テスト (xUnit + FluentAssertions) |

## ビルドとテスト

.NET 10 SDK が必要です。

```powershell
dotnet build NoteBridge.slnx
dotnet test NoteBridge.slnx --filter "Category!=Imap"
```

- トレイアプリ (`NoteBridge.App`) は、ソリューションのプラットフォームが Any CPU のときは x64 でビルドします
- 実際の IMAP に接続するテストには `[Trait("Category", "Imap")]` を付け、テスト専用の IMAP フォルダーを用意して手動で実行します (`--filter "Category=Imap"`)
  - 書き込むのはテスト専用フォルダー `Notes/NoteBridgeTest` だけです
  - アドレスは環境変数 `NOTEBRIDGE_TEST_USER` (または settings.json の `Imap.UserName`)、アプリパスワードは資格情報マネージャーに保存したものを使います

  ```powershell
  $env:NOTEBRIDGE_TEST_USER = "xxxx@gmail.com"
  dotnet test tests/NoteBridge.Core.Tests --filter "Category=Imap" --logger "console;verbosity=detailed"
  ```

## アプリパスワード

Gmail のアプリパスワードは、Windows の資格情報マネージャー (「Windows 資格情報」の汎用資格情報、名前は `NoteBridge:imap:<アドレス>@imap.gmail.com`) に保存します。CLI とトレイアプリで同じものを使います。ソースコード、設定ファイル、ログには書きません。

- 保存していない状態で IMAP に接続するコマンドを実行すると、入力を求められます (画面には表示されません)。認証できたら保存します
- 入れ直すときは `notebridge credential set`、消すときは `notebridge credential remove` を使います

## フェーズ 0: メモの IMAP 形式の確認

IMAP には書き込みません。フォルダーは読み取り専用 (EXAMINE) で開き、本文は既読にしない形 (`BODY.PEEK[]`) で取ります。

1. iPhone の 設定 → アプリ → メール → メールアカウント → Gmail で「メモ」をオンにし、メモアプリで Gmail アカウントの下にフォルダー `NoteBridgeTest` を作って、テスト用のメモを入れる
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
     "LocalFolder": "C:\\Users\\<user>\\Documents\\NoteBridgeTest",
     "Imap": { "UserName": "xxxx@gmail.com", "Folder": "Notes/NoteBridgeTest" }
   }
   ```

   - OneDrive などの同期フォルダーの中は避けてください (別のアプリもファイルを書き換えるため)
   - IMAP フォルダーには、iPhone のメモアプリで Gmail アカウントの下に作ったフォルダー (`Notes/<フォルダー名>`) を指定します。`INBOX` と `[Gmail]` の下は指定できません
2. 何をするかを確かめる (何も書き込みません)

   ```powershell
   notebridge sync --once --dry-run
   ```

3. 初回の同期をする。することを表示するので、確かめて `y` と答えると同期します

   ```powershell
   notebridge sync --once
   ```

4. 監視と定期同期を続ける (Ctrl+C で止める)。保存を検知すると、`DebounceMilliseconds` (既定 2 秒) 待ってから同期します。iPhone 側の変更は `PollIntervalSeconds` (既定 60 秒) ごとの定期同期で取り込みます

   ```powershell
   notebridge watch
   ```

- 状態 DB (`%LOCALAPPDATA%\NoteBridge\state.db`) には同期対象 (フォルダーと IMAP のアドレス・フォルダー) を記録します。settings.json の同期対象を変えると、同期を止めてエラーにします。別の対象と同期し直すときは、NoteBridge を止めて state.db (`state.db-wal` などがあればそれも) を消してから、初回の同期をやり直してください
- 同期は CLI とトレイアプリをあわせて 1 つしか動きません
- ログは `%LOCALAPPDATA%\NoteBridge\logs\` に出します (メモの本文とパスワードは出しません)

## 進み具合

- [x] フェーズ 0: Apple メモの IMAP 形式の実地確認 (読み取りのみ。結果は `docs/note-format.md` にまとめる)
- [x] フェーズ 1: Core の単体実装
- [ ] フェーズ 2: CLI での同期
- [ ] フェーズ 3: トレイ常駐アプリ
- [ ] フェーズ 4 (任意): IMAP IDLE、サブフォルダー対応、OAuth2、MSIX

## 制約

- 扱えるのはプレーンテキストだけです。画像・添付・チェックリスト・表を含むメモは読み取り専用として扱い、上書きしません
- iPhone はメモの編集中に数秒ごとに新しい版を保存し、古い版はラベルを外すだけなので、古い版が Gmail の「すべてのメール」に溜まっていきます。iPhone で削除したメモも同じです。Gmail の設定では防げず、NoteBridge も同期するフォルダーの外には触れないため、片付けません (NoteBridge がメモを更新したときの古い版は、ゴミ箱へ移します)
- Gmail は iOS でプッシュに対応していないため、iPhone 側への反映は「データの取得方法」の設定に従うか、メモアプリを開いたときになります
