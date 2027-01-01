# NoteBridge Release Notes

English | [日本語](ReleaseNotes_ja.md)

## 1.2.0

```text
New features

- Settings now has "Release notes", "More apps", and "Rate this app" under App information.

Improvements

- Buttons under App information are no longer cut off in small windows.
- About this app shows the version more simply.
- The Settings and first sync check windows now fit your screen.
- You now choose the encoding of new files from a list.

Fixes

- Fixed a problem where characters added on your iPhone to a Shift_JIS file, such as emoji, could turn into "?". Such files are now saved as UTF-8 with BOM, with a notification.
- Fixed a problem where files in an unsupported encoding, such as Western ANSI, could be damaged. These files, and Shift_JIS files with user-defined characters, are now skipped with a notification. Save them as UTF-8 to sync.
- Fixed a problem where some notes, such as ones with titles starting with "~", could stop syncing.
- Fixed problems where files could look deleted if you removed their extension from "Extensions to sync" (add it back to sync them), or if their folder, such as one on a network drive, became unavailable during a sync.
- Fixed problems where one unreadable folder or file could stop other syncing, and files in use by another app, or their notes, could be duplicated.
- Fixed a problem where edited notes could multiply in Gmail if old versions could not be moved to Trash.
- Fixed problems where the first sync did not start after a connection failure, or its check window stayed open after Exit or Save.
```

## 1.1.0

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

```text
Initial release.
```
