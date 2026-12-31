# リリースノート / Release notes

Microsoft Store の「このバージョンの新機能」（listingData の `ReleaseNotes`、1,500 文字まで）に入れる文面を、バージョンごとに残す。新しいバージョンを上に足す。各言語のコードブロックの中身を、そのまま貼り付ける。

## 1.2.0

### 日本語（ja-jp）

```text
【改善】
・「このアプリについて」のバージョンに「ストア版」と付けないようにしました。
```

### English (en-us)

```text
Improvements
- The version in About this app no longer shows "Store version".
```

## 1.1.0

### 日本語（ja-jp）

```text
【新機能】
・外観（Windows の設定に合わせる・ライト・ダーク）を設定の画面で選べるようになりました。
・表示の言語の選択肢を「Windows の設定に合わせる」「日本語」「English」にしました。表示の言語は、アプリを起動し直すと切り替わります。選ぶと出る「今すぐ再起動」で、設定を保存してすぐに起動し直せます。

【改善】
・iPhone でメモを削除したとき、前回の同期のあとに Windows でファイルを変えていれば、ファイルを残して新しいメモを作るようにしました。
・同期しているメモが一時的に 1 件も見つからないときは、ファイルを移さずに待つようにしました。
・同期の途中でファイルを保存したときは、iPhone の内容で上書きせず、次の同期で比べ直すようにしました。
・テーマが「Windows の設定に合わせる」のとき、トレイのメニューも Windows のライト・ダークの切り替えに合わせるようにしました。
```

### English (en-us)

```text
New features
- Choose the appearance (Use Windows setting, Light, or Dark) in the Settings window.
- The display language choices are now Use Windows setting, 日本語, and English. The display language changes after you restart the app. Select "Restart now", which appears when you choose a language, to save your settings and restart right away.

Improvements
- When a note is deleted on your iPhone and you changed its file on Windows after the last sync, the file is now kept and a new note is created from it.
- If none of the synced notes can be found for a while, the files are no longer moved.
- If you save a file during sync, it is no longer overwritten with the iPhone version. It is compared again in the next sync.
- When the theme is Use Windows setting, the tray menu now follows when Windows switches between light and dark.
```

## 1.0.0

最初の公開。/ Initial release.
