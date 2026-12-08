# Apple メモの IMAP 形式 (フェーズ 0 の確認結果)

開発指示書の 5 章の「想定」を、実データで確かめた結果です。

| 項目 | 内容 |
|---|---|
| 確認日 | 2026-12-08 |
| iPhone | iOS 27.2.1 (24B156)、言語は日本語 |
| サーバー | Gmail の IMAP (`imap.gmail.com:993`) |
| 確かめたフォルダー | `Notes/NoteBridgeTest` (テスト専用) |
| 方法 | `notebridge dump --list-folders` と `notebridge dump --folder Notes/NoteBridgeTest --trace-versions` (読み取りのみ) |

例の中のメールアドレスと表示名は伏せています。

## 1. フォルダー

| 項目 | 実際の値 |
|---|---|
| 名前空間 / 区切り文字 | `""` / `/` |
| メモのフォルダー | `Notes` (iPhone の言語が日本語でも英語名。iPhone の「メモ」アプリでは「Gmail」の見出しの下に「Notes」と出る) |
| サブフォルダー | `Notes/NoteBridgeTest` |
| すべてのメール | `[Gmail]/すべてのメール` (SPECIAL-USE `\All`) |
| ゴミ箱 | `[Gmail]/ゴミ箱` (SPECIAL-USE `\Trash`) |

- ゴミ箱とすべてのメールは日本語名なので、名前ではなく SPECIAL-USE の属性で特定する (5.3 の想定どおり)
- iPhone の「メモ」アプリの「新規フォルダ」では、Gmail の下にフォルダーを作れなかった (iCloud にしか作れない)。Gmail の Web 画面で「Notes」の下にネストしたラベル `NoteBridgeTest` を作ると、iPhone にも Gmail のフォルダーとして出た
- Gmail の「Notes」ラベルは、Gmail アプリのラベル一覧には出なかった。Web 画面では出る

## 2. ヘッダー

実際のヘッダー (テキストだけのメモ。並び順もこのとおり):

```
Content-Type: text/html;
	charset=utf-8
Content-Transfer-Encoding: quoted-printable
From: =?utf-8?B?<表示名>?= <アカウントのアドレス>
X-Uniform-Type-Identifier: com.apple.mail-note
Mime-Version: 1.0 (iOS/27.2.1 \(24B156\) dataaccessd/1.0)
Date: Tue, 08 Dec 2026 13:18:45 +0900
X-Mail-Created-Date: Tue, 08 Dec 2026 13:18:33 +0900
Subject: =?utf-8?B?44OG44K544OIMeihjA==?=
X-Universally-Unique-Identifier: 486DDC06-161D-46E4-A131-B562432103BB
Message-Id: <6F975ADD-EB7C-458B-A7D0-966FEC623E03@gmail.com>
```

| ヘッダー | 実際の形 |
|---|---|
| `X-Uniform-Type-Identifier` | `com.apple.mail-note` (想定どおり) |
| `X-Universally-Unique-Identifier` | 大文字・ハイフン区切りの UUID (想定どおり)。編集しても変わらない |
| `X-Mail-Created-Date` | RFC 2822 形式、ローカル時刻 (+0900)。編集しても変わらない |
| `Date` | 最終更新日時 (+0900)。IMAP の INTERNALDATE も同じ時刻 |
| `Subject` | 本文の 1 行目。日本語は RFC 2047 の B エンコード (`=?utf-8?B?...?=`) |
| `From` | 表示名 (B エンコード) とアカウントのアドレス |
| `Mime-Version` | `1.0` の後ろに iOS のバージョンのコメントが付く |
| `Content-Type` | `text/html; charset=utf-8` (パラメーターは折り返した行にある)。画像入りは `multipart/related` (4 章) |
| `Content-Transfer-Encoding` | `quoted-printable` (想定どおり) |
| `Message-Id` | **5 章に無い**。`<UUID@gmail.com>` の形で、版ごとに違う値になる |

- IMAP のフラグは `\Seen` だけ
- Gmail のスレッド ID (`X-GM-THRID`) は版ごとに別で、同じメモの版どうしもスレッドにならない

## 3. 本文 (テキストだけのメモ)

- `<body>` に `style="overflow-wrap: break-word; -webkit-nbsp-mode: space; line-break: after-white-space;"` が付く
- **1 行目は `<div>` で囲まれず、`<body>` の直下に置かれる**。2 行目以降は 1 行 = 1 つの `<div>`
- 空行は `<div><br></div>` (想定どおり)
- `</html>` の後ろに改行は無い (quoted-printable のソフト改行 `=` で終わる)
- `<` `>` `&` は `&lt;` `&gt;` `&amp;` になる。`"` はエスケープされない
- 空白は WebKit の編集と同じ規則で `&nbsp;` になる (③ の古い版を順に見て確かめた)
  - 行末の空白は `&nbsp;` になる (例: `“引用”&nbsp;`)。後ろに文字を入れると普通の空白に戻る
  - 空白が続くと、2 つ目以降が `&nbsp;` になる (例: `‘single’ &nbsp;&gt;`)
  - `<body>` の `-webkit-nbsp-mode: space` は、`&nbsp;` を折り返しの上でも普通の空白として扱う指定
  - テキストにするときは `&nbsp;` (U+00A0) を普通の空白として扱えばよい。ファイルにもともと U+00A0 が入っていた場合の扱いは、フェーズ 1 で決める
- 太字は `<b>`
- 絵文字は UTF-8 のまま (4 バイト) 入る

実例 (quoted-printable を復号し、`<body ...>` の属性を省いたもの):

```html
<!-- ① 1 行だけ -->
<html><head></head><body>テスト1行</body></html>

<!-- ② 複数行と空行 -->
<html><head></head><body>テスト複数行<div>2行目</div><div><br></div><div>4行目</div></body></html>

<!-- ③ 日本語と記号 -->
<html><head></head><body>テスト記号<div>&lt;タグ&gt; &amp; “引用” ‘single’ &nbsp;&gt; 終わり 😄</div></body></html>

<!-- ④ 太字 -->
<html><head></head><body>テスト<b>太字</b><div>ここを<b>太字</b></div></body></html>
```

③ では、iPhone で入力した `"` `'` が `“ ”` `‘ ’` になっていた。iPhone のキーボードの「スマート句読点」による入力時の変換で、メモの形式の問題ではない (Windows から書いた `"` がそのまま残るかは、フェーズ 1 で確かめる)。

## 4. 画像入りのメモ

`multipart/related` になり、本文の HTML から `<object>` で画像のパートを参照する。

```
Content-Type: multipart/related;
	type="text/html";
	boundary=Apple-Mail-<UUID>
Content-Transfer-Encoding: 7bit
(ほかのヘッダーは 2 章と同じ)

--Apple-Mail-<UUID>
Content-Type: text/html;
	charset=utf-8
Content-Transfer-Encoding: quoted-printable

<html><head></head><body ...>テスト画像<div><object type="application/x-apple-msg-attachment" data="cid:<ID>@mobilenotes.apple.com"></object><br></div></body></html>

--Apple-Mail-<UUID>
Content-Type: image/jpeg;
	name=image.jpeg;
	x-apple-part-url="<ID>@mobilenotes.apple.com"
Content-Disposition: inline;
	filename=image.jpeg
Content-Transfer-Encoding: base64
Content-Id: <<ID>@mobilenotes.apple.com>

(base64 の画像データ)
--Apple-Mail-<UUID>--
```

- 写真 1 枚でメッセージ全体が約 4.6 MB になった。編集で版が増えるたびに、この大きさのメッセージが作られる
- 開発指示書の 6.7 章の判定 (`object`、multipart を含むメモは読み取り専用) で検出できる

## 5. チェックリスト

Gmail に保存するメモでは、iPhone の「メモ」アプリにチェックリストのボタンが出ず、作れなかった。

## 6. 編集したときの動き (5.3 章)

- iPhone は **編集中に数秒ごとに自動で保存し、保存のたびに同じ UUID で新しいメッセージを追加する**。入力途中の状態 (例: かな漢字変換の前の「テストいちぎょ」) も 1 つの版として保存される
- 新しい版を追加すると、**古い版は `Notes/NoteBridgeTest` のラベルが外れ (ラベル無し)、`[Gmail]/すべてのメール` に残る**。`[Gmail]/ゴミ箱` には入らない
- 今回のテストでは、現在の版 5 件に対して、すべてのメールに古い版が 30 件残っていた (③ は 2 分ほどの入力で古い版が 19 件)
- 版が変わると UID は増え、`Message-Id` も変わる。`X-Mail-Created-Date` と UUID は変わらない
- **新しく作ったメモの最初の版は、本文が空 (ヘッダーの後ろに何も無い) で、`Subject: New Note` (日本語の iPhone でも英語)、`Content-Transfer-Encoding: 7bit`** になる。数秒後に入力した内容の版が追加される。同期のときに、この版から `New Note.txt` を作らないよう注意する
- 1 つのメモの 1 行目を書き換えると (チェックリストを作れなかったメモを画像のメモに書き換えた)、同じ UUID のまま `Subject` が新しい 1 行目に変わった

確認したときの Gmail の設定 (設定 → すべての設定を表示 → メール転送と POP/IMAP → IMAP アクセス):

| 項目 | 設定値 |
|---|---|
| IMAP でメッセージに削除のマークが付けられたとき | 自動消去オフ |
| メッセージに削除のマークが付けられ、最後の表示フォルダから消去されたとき | メールをアーカイブする |

古い版がラベル無しで「すべてのメール」に残ったのは、iPhone が古い版に削除のマークを付けて消去 (EXPUNGE) し、Gmail が「アーカイブする」の設定どおりにラベルを外したためと考えられる。

2 つ目の設定を「メールをゴミ箱に移動する」に変えたあと、iPhone で ① を編集した (13:52) が、編集前の版はやはりラベル無しで「すべてのメール」に残り、ゴミ箱には入らなかった。iPhone が設定を変える前から接続したままで、その接続には前の設定が使われている可能性がある (7 章)。

## 7. 未確認のこと

- Gmail の「メッセージに削除のマークが付けられ、最後の表示フォルダから消去されたとき」を「ゴミ箱に移動」にしたときに、iPhone の古い版がゴミ箱に入るか (iPhone が接続し直したあとで確かめる)
- iPhone でメモを削除したときに、メッセージがどこへ行くか (ゴミ箱、すべてのメール、別のフォルダー)
- Windows から追加 (APPEND) したメモが iPhone でどう表示されるか、1 行目を `<div>` で囲んでも囲まなくても同じに扱われるか (フェーズ 1 のテスト専用フォルダーで確かめる)
