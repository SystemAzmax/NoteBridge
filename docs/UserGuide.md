# NoteBridge User Guide

English | [日本語](UserGuide_ja.md)

NoteBridge syncs text files (`.txt`, `.md`) in a folder on Windows with the notes of a Gmail account in the iPhone Notes app, in both directions, through Gmail.
It runs in the notification area (system tray) and syncs when you save a file and at a regular interval.

The app's screens are in Japanese only. This guide shows each label as it appears on the screen, followed by its meaning in English.

- [1. Getting Started](#1-getting-started)
- [2. Screens and Operations](#2-screens-and-operations)
- [3. Troubleshooting](#3-troubleshooting)
- [4. Uninstall](#4-uninstall)
- [Contact](#contact)

## 1. Getting Started

### What You Need

1. **Turn on Gmail notes on your iPhone**: On your iPhone, go to Settings > Apps > Mail > Mail Accounts > your Gmail account, and turn on Notes.
2. **Create a notes folder to sync**: In the iPhone Notes app, create a folder under your Gmail account (for example, `Windows`). NoteBridge syncs only the notes in this folder and never touches notes in other folders.
3. **Create a Gmail app password**: Turn on 2-Step Verification for your Google account, and then create a 16-character app password at [App passwords](https://myaccount.google.com/apppasswords). Your Google account password cannot be used.
4. **Choose a sync folder**: Choose a folder on Windows for your text files. Avoid folders inside OneDrive or other sync services, because the two syncs would overlap. Files in subfolders are not synced.

### Start the App

Double-click `NoteBridge.exe`.
The app normally shows no window; it shows only an icon in the notification area.
The first time you start it, there are no settings yet, so the 設定 (Settings) window opens.

### Find the Notification Area Icon

The icon appears at the right end of the taskbar, near the clock.
If you can't see it, select "^" (Show hidden icons) on the taskbar; the icon is inside.

To keep it always visible, drag the icon from inside "^" to the area near the clock on the taskbar.

### Set Up and Start Syncing

1. In 同期するフォルダー (Sync folder), enter the folder on Windows (you can choose it with 参照... (Browse)).
2. Enter your Gmail address in Gmail のアドレス (Gmail address) and your app password in アプリパスワード (App password), and then select 接続テスト (Test connection).
3. When 「接続できました。」 (Connected) appears, choose the folder you created on your iPhone (`Notes/folder name`) from the list in IMAP のフォルダー (IMAP folder).
4. Select 保存 (Save). The app password is saved to Windows Credential Manager only when sign-in succeeds.
5. The 「初回の同期の内容を確かめてください」 (Check the first sync) window lists what the sync will do (files and notes to create or update). Nothing has been written yet. Check the list, and then select この内容で同期する (Sync as shown).

Syncing starts. From then on, the app syncs when you save a file and at every 定期同期の間隔 (Sync interval).

## 2. Screens and Operations

### Notification Area Icon

The color of the icon shows the current status. Point to the icon to see the time of the last sync or the error details.

| Icon | Status |
| --- | --- |
| Blue with "N" | Synced |
| Green with "↻" | Syncing |
| Red with "!" | Error (point to the icon to see the details) |
| Gray with "II" | Paused |
| Gray with "N" | Stopped (for example, when settings are needed) |

### Notification Area Menu

Click the icon (left or right) to open the menu. The top line shows the current status.

| Item | Description |
| --- | --- |
| 今すぐ同期 (Sync now) | Syncs right away without waiting for the interval |
| 一時停止 / 再開 (Pause / Resume) | Pauses syncing. While paused, the item changes to 再開 (Resume) |
| 同期フォルダーを開く (Open sync folder) | Opens the sync folder in File Explorer |
| 設定... (Settings...) | Opens the 設定 (Settings) window |
| ログを開く (Open logs) | Opens the folder of activity logs |
| 終了 (Exit) | Exits NoteBridge. The icon disappears |

### Settings

#### 同期するもの (What to Sync)

| Item | Description |
| --- | --- |
| 同期するフォルダー (Sync folder) | The folder on Windows. Files in subfolders are not synced |
| Gmail のアドレス (Gmail address) | The Gmail address where your notes are stored |
| アプリパスワード (App password) | The app password (16 characters) created in your Google account. If one is already saved, enter it only when you want to change it |
| 接続テスト (Test connection) | Checks that the app can connect to Gmail and loads the list of notes folders |
| IMAP のフォルダー (IMAP folder) | The notes folder to sync (`Notes/folder name`). The default is `Notes/Windows` |

#### ファイル (Files)

| Item | Description |
| --- | --- |
| 同期する拡張子 (カンマ区切り) (Extensions to sync, comma-separated) | The types of files to sync. The default is `.txt, .md` |
| iPhone の新しいメモから作るファイルの拡張子 (Extension for files created from new iPhone notes) | The extension of files created from notes you make on your iPhone. The default is `.txt` |
| 新しいファイルの文字コード (Encoding of new files) | The encoding of new files (`utf-8`, `utf-8-bom`, or `shift_jis`). The default is `utf-8`. Existing files keep their original encoding |
| 改行 (Line endings) | The line endings of new files (`CRLF` or `LF`). The default is `CRLF` |
| 上書きする前のファイルを残す世代数 (Number of previous versions to keep) | Before a file is rewritten with an edit from your iPhone, its previous contents are kept in `.notebridge\history` in the sync folder, up to this number. The default is 10. Set 0 to keep none |
| ファイルを削除したら、メモもゴミ箱へ移す (When a file is deleted, also move its note to the trash) | When on, deleting a file moves the matching note to the Gmail trash. Off by default |

#### 動き (Behavior)

| Item | Description |
| --- | --- |
| 定期同期の間隔 (秒、15 以上) (Sync interval, seconds, 15 or more) | How often the app checks for changes on your iPhone. The default is 60 seconds |
| 保存してから同期するまで待つ時間 (ミリ秒) (Wait after saving, milliseconds) | How long the app waits after you save a file before syncing, so that repeated saves are synced together. The default is 2000 milliseconds (2 seconds) |
| Windows にサインインしたら起動する (Start when you sign in to Windows) | When on, NoteBridge starts when you sign in to Windows |
| ドライラン (することをログに出すだけで、何も書き込まない) (Dry run: only log what would be done, write nothing) | When on, the app only writes to the log what syncing would do, and writes nothing to files or notes. Use it to check the behavior |

If you change 同期するフォルダー (Sync folder) or IMAP のフォルダー (IMAP folder) and save, the app asks for confirmation, clears the mapping between files and notes, and starts over from the first sync. Files and notes are not deleted.

#### アプリの情報 (App Information)

These are at the bottom of the 設定 (Settings) window.

| Item | Description |
| --- | --- |
| このアプリについて (About this app) | Shows the app version and other information |
| ライセンス情報 (License information) | Shows the licenses of the software the app uses |
| 使い方 (User guide) | Opens this page (the user guide) in your web browser |

### How Syncing Works

- Note titles and file names: The title of a note is the first line of its text. A new file becomes a note whose text is the contents of the file (if the first line is empty, the file name without the extension is added as the first line). A new note on your iPhone becomes a file named after its title. If the title changes later, the file name is not changed.
- When the same note is edited on both sides (a conflict): The file is kept as it is, the iPhone version is saved as a conflict file named like `original name (iPhone 競合 2026-12-08 1530).txt`, and a notification appears. Compare the two, fix the original file, and save it; the note is then updated with its contents. Delete the conflict file when you no longer need it.
- When a note is deleted on your iPhone: The file is not deleted; it is moved to `.notebridge\trash` in the sync folder.
- Notes with images, checklists, or tables: NoteBridge handles only text, so such notes are treated as read-only. Their files are created as read-only; changes on your iPhone are applied to the files, but changes to the files are not applied to the notes. A notification appears when such a note is found.
- When NoteBridge updates a note, the old version is moved to the Gmail trash. Nothing is permanently deleted.

## 3. Troubleshooting

### Nothing appears after starting the app

NoteBridge runs in the notification area and normally shows no window.
See [Find the Notification Area Icon](#find-the-notification-area-icon) to find the icon.
If you start it again, 「メモブリッジはすでに起動しています。」 (already running) appears.

### 「Gmail の認証に失敗しました」 (Gmail authentication failed) appears

The app password is no longer valid (for example, you changed your Google account password or deleted the app password).
Create a new app password, enter it in アプリパスワード (App password) from 設定... (Settings...), and select 保存 (Save).

### 接続テスト (Test connection) says the notes folder is not found

In the iPhone Settings app, check that Notes is turned on for your Gmail account.
After turning it on, create a note or folder under the Gmail account in the iPhone Notes app; the `Notes` folder is then created in Gmail.

### Changes saved on Windows don't appear on my iPhone

Gmail does not support push to the iPhone, so changes appear on your iPhone according to the Fetch New Data setting in the iPhone Settings app, or when you reopen the Notes app.
Also check that the NoteBridge icon is blue (synced).

### The same note appears twice on my iPhone

This happens when your iPhone and NoteBridge write the same note at the same time. NoteBridge waits 30 seconds, treats it as a conflict, and creates a conflict file.
Fix the file and save it; the note becomes one again.

### Old versions of notes pile up in Gmail's All Mail

While you edit a note, your iPhone saves a new version every few seconds and only removes the label from the old version, so old versions remain in All Mail. This is how the iPhone works, and Gmail settings cannot prevent it.
NoteBridge never touches mail outside the folder it syncs, so it does not clean them up.

### I want to see what the sync is doing

Select ログを開く (Open logs) in the menu to open the log folder. There is one file per day (`app-date.log`).
A log includes the locations of synced files, note titles, and error details. It never includes note contents or passwords.

## 4. Uninstall

Exit NoteBridge with 終了 (Exit) in the menu, and then delete the folder where you put `NoteBridge.exe`.
If you turned on Windows にサインインしたら起動する (Start when you sign in to Windows), turn it off and select 保存 (Save) before deleting.

The following information remains after you delete the folder. Delete it manually if you don't need it.

- Settings, the mapping between files and notes, and logs: the `%LOCALAPPDATA%\NoteBridge` folder
- The app password: `NoteBridge:imap:<address>@imap.gmail.com` under Windows Credentials in Windows Credential Manager
- Previous versions of files and files of notes deleted on your iPhone: the `.notebridge` folder inside the sync folder

Your synced files and notes remain as they are.

## Contact

Please report bugs and send requests through [GitHub Issues](https://github.com/SystemAzmax/NoteBridge/issues).
For privacy, see the [Privacy Policy](PrivacyPolicy.md).
