# NoteBridge User Guide

English | [日本語](UserGuide_ja.md)

NoteBridge syncs text files (`.txt`, `.md`) in a folder on Windows with the notes of a Gmail account in the iPhone Notes app, in both directions, through Gmail.
It runs in the notification area (system tray) and syncs when you save a file, when Gmail tells it about changes on your iPhone, and at a regular interval.

The app's screens are in English or Japanese. By default, the app uses English unless the Windows display language is Japanese. To change it, see [Language](#language). This guide uses the labels of the English screens.

- [1. Getting Started](#1-getting-started)
- [2. Screens and Operations](#2-screens-and-operations)
- [3. Troubleshooting](#3-troubleshooting)
- [4. Uninstall](#4-uninstall)
- [Contact](#contact)

## 1. Getting Started

### What You Need

1. **Turn on Gmail notes on your iPhone**: On your iPhone, go to Settings > Apps > Mail > Mail Accounts > your Gmail account, and turn on Notes.
2. **Decide on a notes folder to sync**: The notes to sync are kept in a folder under `Notes` in Gmail (for example, `Notes/Windows`). NoteBridge syncs only the notes in this folder and never touches notes in other folders.
   The iPhone Notes app cannot create folders under Gmail, so create the folder with **New folder...** in the Settings window (or create a label under `Notes` in Gmail on the web).
3. **Create a Gmail app password**: Turn on 2-Step Verification for your Google account, and then create a 16-character app password at [App passwords](https://myaccount.google.com/apppasswords). Your Google account password cannot be used.
4. **Choose a sync folder**: Choose a folder on Windows for your text files. Avoid folders inside OneDrive or other sync services, because the two syncs would overlap. Files in subfolders are not synced.
   You can sync up to 5 pairs of a Windows folder and an iPhone notes folder. You can also sync only some of the files in a folder.

### Start the App

Install NoteBridge from the Microsoft Store, and start it from **NoteBridge** on the Start menu.
The app normally shows no window; it shows only an icon in the notification area.
The first time you start it, there are no settings yet, so the Settings window opens.

### Find the Notification Area Icon

The icon appears at the right end of the taskbar, near the clock.
If you can't see it, select "^" (Show hidden icons) on the taskbar; the icon is inside.

To keep it always visible, drag the icon from inside "^" to the area near the clock on the taskbar.

### Set Up and Start Syncing

1. Enter your Gmail address in **Gmail address** and your app password in **App password**, and then select **Test connection**.
2. When "Connected." appears, in **Folder 1**, enter the folder on Windows in **Local folder** (you can choose it with **Browse...**), and choose the folder to sync (`Notes/folder name`) from the list in **Notes folder (IMAP)**. If it doesn't exist yet, select **New folder...**, enter a name, and select **Create**. The new folder is selected.
3. To sync other folders too, select **Add folder** and fill them in the same way.
4. Select **Save**. The app password is saved to Windows Credential Manager only when sign-in succeeds.
5. The "Check what the first sync will do" window lists what the sync will do (files and notes to create or update). Nothing has been written yet. Check the list, and then select **Sync as shown**.

Syncing starts. From then on, the app syncs when you save a file and at every **Sync interval**.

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
| Sync now | Syncs right away without waiting for the interval |
| Pause / Resume | Pauses syncing. While paused, the item changes to Resume |
| Open sync folder | Opens the sync folder in File Explorer. When there are two or more sync folders, you choose the folder to open |
| Settings... | Opens the Settings window |
| Open logs | Opens the folder of activity logs |
| Exit | Exits NoteBridge. The icon disappears |

### Settings

#### What to sync

| Item | Description |
| --- | --- |
| Gmail address | The Gmail address where your notes are stored |
| App password | The app password (16 characters) created in your Google account. If one is already saved, enter it only when you want to change it |
| Test connection | Checks that the app can connect to Gmail and loads the list of notes folders |

#### Folders to sync

Each folder on Windows (local folder) is synced with a notes folder on your iPhone. You can add up to 5 pairs.
The same folder cannot be used in two pairs.

| Item | Description |
| --- | --- |
| Local folder | The folder on Windows. Files in subfolders are not synced |
| Notes folder (IMAP) | The notes folder to sync (`Notes/folder name`). The default for the first pair is `Notes/Windows` |
| New folder... | Creates a notes folder under `Notes` in Gmail and uses it for this pair. If a folder with the same name already exists, it is selected instead. It appears under Gmail in the iPhone Notes app (it may take a little while to show up) |
| Sync all files in the folder | Syncs all files in the folder. Files are created from notes you make on your iPhone. This is the default |
| Sync only the selected files | Syncs only the files you check in the list of files shown below. No files are created from notes you make on your iPhone |
| Remove | Removes this pair from the settings. Files and notes are not deleted |
| Add folder | Adds a pair |

#### Files

| Item | Description |
| --- | --- |
| Extensions to sync (comma-separated) | The types of files to sync. The default is `.txt, .md`. If you remove an extension, files with that extension stop syncing (neither the files nor the notes are deleted; if you add it back, syncing continues from where it stopped) |
| Extension for files created from new iPhone notes | The extension of files created from notes you make on your iPhone. The default is `.txt` |
| Encoding of new files | The encoding of new files (`utf-8`, `utf-8-bom`, or `shift_jis`). The default is `utf-8`. Existing files keep their original encoding. In both cases, if a note contains characters that the encoding cannot store (such as emoji in `shift_jis`), the file is saved as UTF-8 with BOM and a notification appears |
| Line endings | The line endings of new files (`CRLF` or `LF`). The default is `CRLF` |
| Number of previous versions to keep before overwriting a file | Before a file is rewritten with an edit from your iPhone, its previous contents are kept in `.notebridge\history` in the sync folder, up to this number. The default is 10. Set 0 to keep none |
| When a file is deleted, also move its note to the trash | When on, deleting a file moves the matching note to the Gmail trash. Off by default |

#### Behavior

| Item | Description |
| --- | --- |
| Sync interval (seconds, 15 or more) | How often the app checks for changes on your iPhone. The default is 60 seconds, and the longest is 86400 seconds (1 day) |
| Wait after saving before syncing (milliseconds) | How long the app waits after you save a file before syncing, so that repeated saves are synced together. The default is 2000 milliseconds (2 seconds). The app also waits this long after it is told about changes on your iPhone |
| Reflect changes made on iPhone right away (IMAP IDLE) | When on, Gmail tells the app about changes on your iPhone right away, and they usually reach your files on Windows in about 10 seconds. This uses one more connection to Gmail for each pair of folders. When off, changes are still reflected at every **Sync interval**. On by default |
| Start when you sign in to Windows | When on, NoteBridge starts when you sign in to Windows |
| Dry run (only log what would be done; write nothing) | When on, the app only writes to the log what syncing would do, and writes nothing to files or notes. Use it to check the behavior |
| Theme (under **Appearance**) | The color mode of the app: Use Windows setting, Light, or Dark. The Settings window changes right away when you choose one; the menu and other windows change when you save. The default is Use Windows setting |
| Display language (under **Language**) | The language of the app's screens: Use Windows setting, 日本語 (Japanese), or English. See [Language](#language) |

When you add a pair, or change **Local folder** or **Notes folder (IMAP)** of a pair, and save, that pair starts over from the first sync (you check what it will do before it syncs). Files and notes are not deleted.
If you cancel the first sync of a pair, that pair is not synced and the other pairs keep syncing. Select **Sync now** to show the check again.
A pair whose first sync is not done is also not synced while its **Local folder** cannot be found. When the folder is available again, select **Sync now**. If all of your pairs are in this state, the check appears automatically when a folder becomes available.

#### App information

These are at the bottom of the Settings window.

| Item | Description |
| --- | --- |
| About this app | Shows the app version and other information |
| License information | Shows the licenses of the software the app uses |
| User guide | Opens this page (the user guide) in your web browser |
| Release notes | Shows what changed in each version in your web browser |
| More apps | Shows other apps by this app's developer in your web browser |
| Rate this app | Opens the ratings and reviews page in the Microsoft Store |

### Language

Choose the language in **Display language** under **Language** in the Settings window, and then select **Save**. The display language changes after you restart the app.
To restart right away, select **Restart now**, which appears when you choose a language. The app saves your settings and restarts.

| Choice | Language used |
| --- | --- |
| Use Windows setting | Japanese if the Windows display language is Japanese; otherwise English. This is the default |
| 日本語 | Japanese |
| English | English |

The language also applies to notifications, the app name (メモブリッジ in Japanese, NoteBridge in English), the names of conflict files, and the names of files created from notes without a title (`無題` in Japanese, `Untitled` in English).
Logs are always written in Japanese.

### How Syncing Works

- Note titles and file names: The title of a note is the first line of its text. A new file becomes a note whose text is the contents of the file (if the first line is empty, the file name without the extension is added as the first line). A new note on your iPhone becomes a file named after its title (characters that Windows does not allow are replaced with full-width ones, and `_` is added if the name would be one that is not synced, such as a name starting with `~`). If the title changes later, the file name is not changed.
- When the same note is edited on both sides (a conflict): The file is kept as it is, the iPhone version is saved as a conflict file named like `original name (iPhone conflict 2026-12-08 1530).txt`, and a notification appears. Compare the two, fix the original file, and save it; the note is then updated with its contents. Delete the conflict file when you no longer need it. (When the app is in Japanese, the name is like `original name (iPhone 競合 2026-12-08 1530).txt`. Conflict files are not synced, whichever name they have.)
- When a note is deleted on your iPhone: The file is not deleted; it is moved to `.notebridge\trash` in the sync folder.
  - If you changed the file after the last sync, the file stays where it is, and a new note is created from it.
  - If a pair syncs two or more notes and none of them can be found, this may be temporary, so the files are not moved.
- When you move a note on your iPhone to the folder of another pair: In the pair it was moved from, the file is moved to `.notebridge\trash` as if the note were deleted; in the pair it was moved to, a new file is created.
- When you sync only the selected files: If you uncheck a file, it stops syncing, but the app remembers which note it matches; if you check it again, syncing continues from where it stopped. If a note has the same contents as a selected file, the app matches them instead of creating a new note.
- Notes with images, checklists, or tables: NoteBridge handles only text, so such notes are treated as read-only. Their files are created as read-only; changes on your iPhone are applied to the files, but changes to the files are not applied to the notes. A notification appears when such a note is found, and when a note becomes read-only because you added a photo or other content on your iPhone.
  - If you turn off the read-only attribute and edit the file, and the note is also edited on your iPhone, there is a conflict. Copy the contents of the newest conflict file into the original file and save it; the conflict then ends, and changes on your iPhone are applied to the file again.
- File encodings: Files in UTF-8, UTF-16 with a BOM, and Shift_JIS can be synced. When a file is found to be in another encoding (such as a Western ANSI encoding), or is a Shift_JIS file that contains user-defined characters or characters stored with nonstandard codes, it is not synced, so that its contents are not damaged, and a notification appears. While there are such files, point to the icon to see how many.
  - If a file in another encoding, such as a Western ANSI encoding, can also be read as Shift_JIS by chance, the app cannot tell the difference. The file is synced, and its note is garbled on your iPhone. To fix it, see ["Some files are not synced" appears](#some-files-are-not-synced-appears).
- When NoteBridge updates a note, the old version is moved to the Gmail trash. Nothing is permanently deleted.

## 3. Troubleshooting

### Nothing appears after starting the app

NoteBridge runs in the notification area and normally shows no window.
See [Find the Notification Area Icon](#find-the-notification-area-icon) to find the icon.
If you start it again, "NoteBridge is already running." appears.

### "Gmail authentication failed" appears

The app password is no longer valid (for example, you changed your Google account password or deleted the app password).
Create a new app password, enter it in **App password** from **Settings...**, and select **Save**.

### "Some files are not synced" appears

The encoding of the files is not supported. Open each file in Notepad or another editor, check that the text is shown correctly, and save it again under the same name with **UTF-8** as the encoding. The file is synced after you save it.
To find the files that are not synced, select **Open logs** on the menu and check the log.

If a file looks right on Windows but its note is garbled on your iPhone, you can fix it in the same way. Fix it before you edit the note on your iPhone.
If you add characters such as emoji to the garbled note, the file on Windows also changes to the garbled text. The contents before the change are kept in `.notebridge\history` in the sync folder.

### "Folder not synced" or "Some files could not be synced" appears

The icon turns red, and the message appears when you point to it. The other folders and files keep syncing.

- Folder not synced: Check that the **Local folder** can be found. A folder on a network drive or a USB drive is synced automatically within about a minute after it is connected.
- Some files could not be synced: You do not have permission to read the file, or it contains a character that the app cannot handle. Select **Open logs** on the menu to see the file name and the reason.
  - If the log says that the trash folder (IMAP \Trash) could not be found, open the **Labels** tab in the Gmail settings in your web browser, select **Show in IMAP** for **Trash**, and then restart the app (the same message may keep appearing until you restart it). The app moves the previous version of a note to Trash in Gmail, so it does not change notes when it cannot find Trash.

### Test connection says the notes folder is not found

In the iPhone Settings app, check that Notes is turned on for your Gmail account.
After turning it on, create a note under the Gmail account in the iPhone Notes app; the `Notes` folder is then created in Gmail.

### Changes saved on Windows don't appear on my iPhone

Gmail does not support push to the iPhone, so changes appear on your iPhone according to the Fetch New Data setting in the iPhone Settings app, or when you reopen the Notes app.
Also check that the NoteBridge icon is blue (synced).

### The same note appears twice on my iPhone

This happens when your iPhone and NoteBridge write the same note at the same time. NoteBridge waits 30 seconds, treats it as a conflict, and creates a conflict file.
Fix the file and save it; the note becomes one again.

### Old versions of notes pile up in Gmail's All Mail

While you edit a note, your iPhone saves a new version every few seconds and only removes the label from the old version, so old versions remain in All Mail. This is how the iPhone works, and Gmail settings cannot prevent it.
NoteBridge never touches mail outside the folder it syncs, so it does not clean them up.

### NoteBridge doesn't start when I sign in to Windows

If a message says that NoteBridge is turned off in startup apps when you turn on **Start when you sign in to Windows** in **Settings** and select **Save**,
turn NoteBridge on in Startup apps in Task Manager, or in Windows Settings > Apps > Startup.

### I want to see what the sync is doing

Select **Open logs** in the menu to open the log folder. There is one file per day (`app-date.log`).
A log includes the locations of synced files, the titles and folder names of notes, your Gmail address, error details, and so on. It never includes note contents or passwords. Logs are written in Japanese.

## 4. Uninstall

Exit NoteBridge with **Exit** in the menu, and then right-click **NoteBridge** on the Start menu and select **Uninstall**
(you can also uninstall it from Settings > Apps > Installed apps).
Settings, the mapping between files and notes, and logs (the `LocalState` folder in NoteBridge's package folder (its name contains `NoteBridge_`) in `%LOCALAPPDATA%\Packages`) are deleted when you uninstall the app.

The following information remains after you uninstall the app. Delete it manually if you don't need it.

- The app password: `NoteBridge:imap:<address>@imap.gmail.com` under Windows Credentials in Windows Credential Manager
- Previous versions of files and files of notes deleted on your iPhone: the `.notebridge` folder inside the sync folder

Your synced files and notes remain as they are.

## Contact

Please report bugs and send requests through [GitHub Issues](https://github.com/SystemAzmax/NoteBridge/issues).
For privacy, see the [Privacy Policy](PrivacyPolicy.md).
