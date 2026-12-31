# NoteBridge Release Notes

English | [日本語](ReleaseNotes_ja.md)

## 1.2.0

New features

- Settings now has "Release notes", "More apps", and "Rate this app" under App information.

Improvements

- The text of the buttons under App information is no longer cut off in a small window.
- The version in About this app is now shown more simply.
- The Settings window and the first sync check window now open at a size that fits the screen.
- You now choose the encoding of new files from a list.

Fixes

- Fixed a problem where, if you added characters that Shift_JIS cannot store (such as emoji) on your iPhone to the note of a Shift_JIS file, they could turn into "?" in the file and the note. Such files are now saved as UTF-8 with BOM, and a notification appears.
- Fixed a problem where files in an unsupported encoding, such as a Western ANSI encoding, could be damaged. These files, and Shift_JIS files with user-defined characters, are no longer synced, and a notification appears. Save them as UTF-8 to sync them.
- Fixed a problem where some notes, such as those with a title starting with "~", could stop syncing.
- Fixed a problem where removing an extension from "Extensions to sync" made the app treat files with that extension as deleted. If you add the extension back, syncing continues.
- Fixed a problem where one unreadable folder or file could stop other syncing.
- Fixed a problem where the first sync did not start after a connection failure.
- Fixed a problem where Exit and Save did not work while the first sync check window was open.

## 1.1.0

New features

- Choose the appearance (Use Windows setting, Light, or Dark) in the Settings window.
- The display language choices are now Use Windows setting, 日本語, and English. The display language changes after you restart the app. Select "Restart now", which appears when you choose a language, to save your settings and restart right away.

Improvements

- When a note is deleted on your iPhone and you changed its file on Windows after the last sync, the file is now kept and a new note is created from it.
- If none of the synced notes can be found for a while, the files are no longer moved.
- If you save a file during sync, it is no longer overwritten with the iPhone version. It is compared again in the next sync.
- When the theme is Use Windows setting, the tray menu now follows when Windows switches between light and dark.

## 1.0.0

Initial release.
