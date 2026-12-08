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

## 進み具合

- [ ] フェーズ 0: Apple メモの IMAP 形式の実地確認 (読み取りのみ。結果は `docs/note-format.md` にまとめる)
- [ ] フェーズ 1: Core の単体実装
- [ ] フェーズ 2: CLI での同期
- [ ] フェーズ 3: トレイ常駐アプリ
- [ ] フェーズ 4 (任意): IMAP IDLE、サブフォルダー対応、OAuth2、MSIX

## 制約

- 扱えるのはプレーンテキストだけです。画像・添付・チェックリスト・表を含むメモは読み取り専用として扱い、上書きしません
- Gmail は iOS でプッシュに対応していないため、iPhone 側への反映は「データの取得方法」の設定に従うか、メモアプリを開いたときになります
