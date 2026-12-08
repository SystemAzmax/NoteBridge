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
| `Subject` | 本文の 1 行目。日本語は RFC 2047 でエンコードする。ふだんは B エンコード (`=?utf-8?B?...?=`) で、英数字が多い件名では Q エンコード (`=?utf-8?Q?...?=`) と折り返しになることもある |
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

2 つ目の設定を「メールをゴミ箱に移動する」に変えて確かめたが、**iPhone の古い版は設定に関係なく、ラベル無しで「すべてのメール」に残った**。

- 設定を変えた直後に ① を編集した (13:52): 編集前の版はゴミ箱に入らなかった
- iPhone を Gmail につなぎ直して (機内モードのオン・オフと「メモ」アプリの再起動) から ① をもう一度編集した (14:07): 編集前の版はやはりゴミ箱に入らなかった

iPhone が古い版をどの IMAP コマンドで消しているかは、サーバー側からは分からない。いずれにしても、Gmail の設定では古い版が溜まるのを防げない。効果が無かったので、確認のあと設定は「メールをアーカイブする」に戻した。

これを受けて、開発指示書の受け入れ基準 9 は「NoteBridge がメモを更新したときの古い版」に限ることにした (iPhone の古い版の片付けはフェーズ 4 の候補)。

## 7. iPhone でメモを削除したとき

- `テスト削除` を iPhone で削除すると、**全部の版がラベル無しで「すべてのメール」に残った**。ゴミ箱には入らず、新しい IMAP フォルダーも作られなかった (Gmail の設定は「ゴミ箱に移動」にした状態)。iPhone の「メモ」アプリでも、Gmail の下に「最近削除した項目」のようなフォルダーは出なかった
- IMAP から見ると、削除したメモは編集で古くなった版と同じ状態 (ラベル無し) になる。**削除は「同期するフォルダーからその UUID のメッセージが無くなったこと」でしか分からない**
- iPhone は編集のときに「新しい版の追加」と「古い版の消去」を別々に行うので、その間に同期すると、一瞬メモが無いように見える可能性がある。削除と判断するのは、続けて数回の照合で無かったときにするなど、フェーズ 1 で対策を決める

## 8. NoteBridge が作ったメモ (フェーズ 1 で確認)

`ImapNoteStore` で `Notes/NoteBridgeTest` にメモを作り (APPEND)、1 回更新し (APPEND と古い版のゴミ箱への MOVE)、iPhone で表示と編集を確かめた (2026-12-08)。

- 複数行、空行、記号 (`< > & " '` と `&amp;` という文字列)、行頭の空白、続く空白、タブ、絵文字 (ZWJ の連結を含む) を含むメモが、iPhone で正しく表示された
- 更新した古い版は、ゴミ箱に 1 件入った
- iPhone で編集したあとの版を読み戻すと、iPhone での変更 (行の書き換えと追記) が入り、それ以外の行は変わっていなかった
- iPhone が編集して保存し直した HTML は、NoteBridge が書いた形と同じだった
  - タブの `<span class="Apple-tab-span" style="white-space:pre">` と、空白の `&nbsp;` はそのまま残る
  - `X-Mail-Created-Date` は NoteBridge が書いた作成日時を引き継ぐ

## 9. iPhone と NoteBridge が同時に書いたとき (フェーズ 2 で確認)

`watch` で同期しながら、同じメモを iPhone と Windows (`新規.txt`) で同時に編集した (2026-12-08)。フォルダーと「すべてのメール」「ゴミ箱」の版は次のとおり。

| UID | Date | 書いた側 | 内容 | 確認したときの場所 |
|---|---|---|---|---|
| 56 | 17:29:56 | NoteBridge | (空行) / 新規 テキスト ドキュメント | すべてのメール (ラベル無し) |
| 57 | 17:30:20 | iPhone (56 をもとに編集) | (空行) / 新規 テキスト ドキュメント / あああ | ゴミ箱 |
| 58 | 17:30:35 | NoteBridge | 新規 テキスト ドキュメント / vvvv | ゴミ箱 |
| 59 | 17:32:05 | NoteBridge | 新規 テキスト ドキュメント / vvvvaaa | `Notes/NoteBridgeTest` |

- iPhone は自分が編集した版 (56) のラベルだけを外し、知らなかった NoteBridge の版 (58) は残した。そのため **57 と 58 の 2 つの版がフォルダーに並び、iPhone のメモに 2 つ表示された**
- NoteBridge は 58 を書く直前に `SEARCH HEADER X-Universally-Unique-Identifier` で新しい版が無いかを確かめたが、57 は見つからなかった。57 の UID は 58 より小さいので、58 を書く前に追加されていた。Gmail の検索が、追加された直後のメッセージをすぐには拾わなかったと考えている
  - 一覧のあとに追加された UID の範囲 (`UID FETCH <最後に見た UID + 1>:*`) のヘッダーを読めば、追加の直後でも見つかることを `ImapNoteStoreTests` で確かめた
  - ただし、**フォルダーを開いたままの接続からは、別の接続 (iPhone) が追加したメッセージが見えないことがある**。2 つの接続を使うテストで、開いたままの接続の `UID FETCH` は、別の接続が追加したばかりの版を返さなかった。フォルダーを選び直す (SELECT / EXAMINE) と見えた。そのため、NoteBridge は読み書きのたびにフォルダーを選び直す
- 当時の NoteBridge は、並んだ版のうち Date の新しい 58 を最新とし、57 を古い版として扱った。そのため 59 を書いたときに 57 をゴミ箱へ移し、iPhone の編集 (あああ) が Windows に届かなかった。これを受けて、**同じメモの版が並んだままなら競合として扱う**ことにした (開発指示書 6.5)
- ゴミ箱へ移したあとも、iPhone では「あああ」の版が見えていた (確認した時点)
- 1 行目が空のメモでは、iPhone は **空でない最初の行を Subject にする** (57 の Subject は「新規 テキスト ドキュメント」)。NoteBridge も同じにした

直したあとに、もう一度同時に編集した (18:14、メモ「競合テスト」)。

- NoteBridge が 64 → 66 と更新する直前に iPhone が 64 をもとにした版 (65) を追加しており、このときはフォルダーを選び直していなかったので、更新の直前の確認をすり抜けた
- 65 と 66 が並んだのを 18:15:14 に見つけ、30 秒待ったあと、18:16:30 に iPhone の版 (65) を `競合テスト (iPhone 競合 2026-12-08 1816).txt` に保存した。Windows のファイルはそのまま残った

## 10. IMAP IDLE で変化を知らされるまでの時間 (フェーズ 4 で確認)

`Notes/NoteBridgeTest` を開いて待っている接続に、別の接続 (iPhone の代わり) からメモを追加して、追加が知らされるまでの時間を測った (2026-12-08)。

| 待ち方 | 知らされるまでの時間 |
|---|---|
| IDLE (MailKit の既定どおり 9 分ごとにかけ直す) | 28.7 / 82.4 / 29.2 / 26.0 / 55.3 秒 |
| フォルダーを開いたまま、2 秒ごとに NOOP | 1.8 / 1.6 / 12.5 / 13.7 秒 |
| 別の接続から、2 秒ごとに STATUS (UIDNEXT) | 1.9 / 3.8 / 3.7 / 16.5 秒 |
| IDLE を 5 秒ごとにかけ直す | 12.3 / 11.4 秒 |
| IDLE を 10 秒ごとにかけ直す | 9.3 / 10.2 / 8.6 / 8.5 / 8.3 / 8.8 / 8.8 / 17.1 秒。1 回は 45 秒を超えた |

- **Gmail は、IDLE 中の接続への知らせを 30〜80 秒ほど遅らせる**。IDLE をかけたままでは、定期同期 (既定 60 秒) とあまり変わらない
- 一方、NOOP を送ったり IDLE をかけ直したりすると (サーバーに確かめ直すと)、その時点の変化をすぐに返す。残る遅れは、Gmail 側で追加が反映されるまでの時間 (2〜15 秒ほど。まれにもっと遅れる)
- これを受けて、NoteBridge は **IDLE を 10 秒ごとにかけ直す** ことにした (開発指示書 6.2)。知らせが遅れても、定期同期で拾える
