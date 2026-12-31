# NoteBridge

English | [日本語](README_ja.md)

NoteBridge is a notification-area (system tray) app that syncs text files (`.txt` / `.md`) on Windows with the iPhone Notes app in both directions. Its Japanese name is メモブリッジ, which the app shows when its language is Japanese.

Your iPhone notes are stored in the Notes of a Gmail account. NoteBridge reads and writes those notes over Gmail's IMAP and matches them against a sync folder on Windows. iCloud notes are not supported.

The tray app's screens are in English or Japanese (by default, Japanese if the Windows display language is Japanese, and English otherwise). The CLI and the logs are in Japanese. For requirements and design, see [docs/NoteBridge_開発指示書.md](docs/NoteBridge_開発指示書.md) (in Japanese).

## Documents

| Document | Contents |
|---|---|
| [User Guide](docs/UserGuide.md) | How to use the app and troubleshooting |
| [Release Notes](docs/ReleaseNotes.md) | What changed in each version |
| [Privacy Policy](docs/PrivacyPolicy.md) | What information the app handles and where it is stored |
| [Build Guide](docs/BuildGuide.md) (in Japanese) | App names, version numbers, release notes, regenerating the license notices and the icon, the Store package |
| [Development specification](docs/NoteBridge_開発指示書.md) (in Japanese) | Requirements and design |
| [Note format](docs/note-format.md) (in Japanese) | The IMAP format of notes and iPhone behavior, verified with real data |

## Projects

| Project | Contents |
|---|---|
| `src/NoteBridge.Core` | Sync logic (no UI dependencies): `Sync` / `Notes` / `Conversion` / `Local` / `State` / `Services` |
| `src/NoteBridge.Cli` | CLI used in phases 0–2 (`notebridge dump` / `sync --once [--dry-run]` / `watch`) |
| `src/NoteBridge.App` | WinUI 3 notification-area app (phase 3) |
| `src/NoteBridge.Package` | Project for the Store package (MSIX) (phase 4; build it with Visual Studio) |
| `tests/NoteBridge.Core.Tests` | Unit tests for Core (xUnit + FluentAssertions) |
| `tests/NoteBridge.App.Tests` | Unit tests for the app (only the `Services` that can be tested without showing a window) |
| `tools/notices` | Script that generates the license notices (`ThirdPartyNotices.txt`) |
| `tools/icon` | Scripts and source image for the exe icon and the Store package images |
| `tools/StoreScreenshots` | Script that creates the screenshots for the Store listing (`docs/BuildGuide.md`) |

## Build and Test

Requires the .NET 10 SDK.

```powershell
dotnet build src/NoteBridge.Cli
dotnet build src/NoteBridge.App -p:Platform=x64
dotnet test tests/NoteBridge.Core.Tests
dotnet test tests/NoteBridge.App.Tests -p:Platform=x64
```

- The solution (`NoteBridge.slnx`) contains the Store package project (`src/NoteBridge.Package`), which only Visual Studio's MSBuild can build, so build each project separately with `dotnet`. In Visual Studio, you can build the whole solution
- The app (`NoteBridge.App`) and its tests are built for x64 when the solution platform is Any CPU
- Tests that connect to a real IMAP server are marked with `[ImapFact]` and `[Trait("Category", "Imap")]`. They are skipped unless the environment variable `NOTEBRIDGE_TEST_IMAP` is `1`. Create the test-only IMAP folder `Notes/NoteBridgeTest` in Gmail, and then run them manually
  - They write only to the test-only folder `Notes/NoteBridgeTest`
  - The address comes from the environment variable `NOTEBRIDGE_TEST_USER` (or `Imap.UserName` in settings.json), and the app password comes from Credential Manager

  ```powershell
  $env:NOTEBRIDGE_TEST_IMAP = "1"
  $env:NOTEBRIDGE_TEST_USER = "xxxx@gmail.com"
  dotnet test tests/NoteBridge.Core.Tests --filter "Category=Imap" --logger "console;verbosity=detailed"
  ```

## App Password

The Gmail app password is stored in Windows Credential Manager (a generic credential under Windows Credentials, named `NoteBridge:imap:<address>@imap.gmail.com`). The CLI and the app share it. It is never written to source code, settings files, or logs.

- If you run a command that connects to IMAP when no password is saved, you are asked to enter one (it is not shown on the screen). It is saved once sign-in succeeds
- To replace it, use `notebridge credential set`; to remove it, use `notebridge credential remove`

## Phase 0: Checking the IMAP Format of Notes

Nothing is written to IMAP. Folders are opened read-only (EXAMINE), and message bodies are fetched without marking them as read (`BODY.PEEK[]`).

1. On your iPhone, go to Settings > Apps > Mail > Mail Accounts > Gmail and turn on Notes. In Gmail on the web, create a label `NoteBridgeTest` nested under `Notes` (the iPhone Notes app cannot create folders under Gmail), and add some test notes to it in the Notes app
2. Check the folder names and attributes (replace `xxxx@gmail.com` with your Gmail address)

   ```powershell
   notebridge dump --list-folders --user xxxx@gmail.com
   ```

3. Dump the test folder. With `--trace-versions`, the UUIDs of the dumped notes are also searched in All Mail and Trash, and only the matching messages (such as old versions) are dumped. To find notes that are not in the folder (such as notes deleted on the iPhone), specify their UUIDs with `--uuid`

   ```powershell
   notebridge dump --folder Notes/NoteBridgeTest --trace-versions --user xxxx@gmail.com
   ```

   When running from the repository folder, use `dotnet run --project src/NoteBridge.Cli --` instead of `notebridge`.

   The output goes to `%LOCALAPPDATA%\NoteBridge\dump\<folder name>\<date and time>\` (change it with `--out`). It contains your email address and note contents, so do not add it to the repository.

If you omit `--user`, `Imap.UserName` in `%LOCALAPPDATA%\NoteBridge\settings.json` is used.

The verified format is summarized in [docs/note-format.md](docs/note-format.md) (in Japanese).

## Phase 2: Syncing with the CLI

1. Create the sync folder and write `%LOCALAPPDATA%\NoteBridge\settings.json` (the items are in chapter 8 of the specification; items you omit use their defaults)

   ```json
   {
     "Folders": [
       { "LocalFolder": "C:\\Users\\<user>\\Documents\\NoteBridgeTest", "ImapFolder": "Notes/NoteBridgeTest" }
     ],
     "Imap": { "UserName": "xxxx@gmail.com" }
   }
   ```

   - `Folders` can have up to 5 pairs of a local folder and a Notes folder. Add `"AllFiles": false, "Files": ["TODO.txt"]` to a pair to sync only the selected files (no files are created from notes made on the iPhone)
   - Avoid folders inside OneDrive or other sync services (other apps also rewrite the files there)
   - For the Notes folder (`ImapFolder`), specify the folder you created under the Gmail account in the iPhone Notes app (`Notes/<folder name>`). Folders under `INBOX` and `[Gmail]` cannot be used
   - Settings files in the previous format (a single pair in `LocalFolder` and `Imap.Folder`) can still be read
2. Check what will be done (nothing is written)

   ```powershell
   notebridge sync --once --dry-run
   ```

3. Run the first sync. It shows what it will do; check it and answer `y` to sync

   ```powershell
   notebridge sync --once
   ```

4. Keep watching and syncing periodically (stop with Ctrl+C). When a save is detected, it waits `DebounceMilliseconds` (2 seconds by default) before syncing. Changes on the iPhone are picked up by the periodic sync every `PollIntervalSeconds` (60 seconds by default). When `UseImapIdle` is on (the default), a separate IMAP connection also waits with IMAP IDLE, and changes on the iPhone usually reach Windows in about 10 seconds

   ```powershell
   notebridge watch
   ```

- A state database is kept for each pair in `%LOCALAPPDATA%\NoteBridge\state\`. Its name comes from the sync target (the folder, and the IMAP address and folder), so if you change a pair's folders in settings.json, that pair starts over from the first sync (`watch` does not start while any pair still needs its first sync). A `state.db` in the previous format is moved to the place of the pair with the same sync target, if there is one
- A detected save or an IMAP IDLE notification syncs only that pair. The periodic sync syncs all pairs
- Only one sync can run at a time, across the CLI and the app
- Logs are written to `%LOCALAPPDATA%\NoteBridge\logs\` (note contents and passwords are never logged)

## Phase 3: Notification-Area App

When you start the app (`src/NoteBridge.App`), it shows an icon in the notification area and keeps syncing. Its only windows are the settings window and the first-sync confirmation.

To run it, debug `src/NoteBridge.Package` in Visual Studio (see "Visual Studio で動かす" in the [Build Guide](docs/BuildGuide.md), in Japanese).

- The icon color shows the status: blue (synced), green (syncing), red (error), gray (paused or stopped). Point to the icon to see the time of the last sync or the error details
- Click the icon to open the menu: Sync now / Pause or Resume / Open sync folder / Settings / Open logs / Exit
- If there are no settings (the first time you start it), the settings window opens. Enter the app password and select Test connection to choose the Notes folder from a list. New folder... creates a notes folder under `Notes` in Gmail. The app password is saved to Credential Manager only when sign-in succeeds
- In Folders to sync in the settings window, you can add up to 5 pairs of a local folder and a Notes folder. If you choose "Sync only the selected files" for a pair, you can check the files to sync in a list of the files in the folder
- The first sync shows a list of what it will do and asks for confirmation before syncing
- When you add a pair or change a pair's folders, that pair starts over from the first sync. If you cancel the first sync of a pair, that pair is not synced and the other pairs keep syncing (select Sync now to check it again)
- When there are two or more pairs, you can choose the folder to open from Open sync folder
- Notifications appear on conflicts, on authentication failures, when read-only notes are found, when the encoding of a file is changed to UTF-8, and when files with an unsupported encoding are found
- Choose the theme in Appearance in the settings window: Use Windows setting, Light, or Dark
- Choose the display language in Language in the settings window: Use Windows setting, 日本語, or English. It changes after you save and restart the app (Restart now saves your settings and restarts right away). Conflict file names also follow it (`(iPhone conflict yyyy-MM-dd HHmm)` in English)
- Turning on "Start when you sign in to Windows" registers the app with the package's StartupTask
- It does not sync at the same time as the CLI's sync / watch. Stop one before using the other
- Logs are written to `logs\app-<date>.log` in the data folder (see Phase 4)
- From App information at the bottom of the settings window, you can open About this app (version), License information, User guide, Release notes, More apps (other apps by the developer), and Rate this app (the ratings and reviews page in the Microsoft Store)

For details on each setting and troubleshooting, see the [User Guide](docs/UserGuide.md).

## Phase 4: Store Package

NoteBridge is distributed only through the Microsoft Store.
The Store package (MSIX) is built with the wapproj in `src/NoteBridge.Package` (requires Visual Studio's MSBuild).

- Settings, state databases, and logs are kept in the package's own folder (`%LOCALAPPDATA%\Packages\<package family name>\LocalState`). They are not shared with the CLI, which uses `%LOCALAPPDATA%\NoteBridge`
- "Start when you sign in to Windows" is registered with the package's StartupTask
- The Windows App SDK comes from the Store framework package, and the .NET runtime is included in the package

For how to build the package and submit it to the Store, see "ストア版のパッケージ" (Store package) in the [Build Guide](docs/BuildGuide.md) (in Japanese).

## Progress

- [x] Phase 0: Field check of the IMAP format of Apple Notes (read-only; results in `docs/note-format.md`)
- [x] Phase 1: Core implementation
- [x] Phase 2: Syncing with the CLI
- [x] Phase 3: Notification-area app
- [x] Phase 4 (optional)
  - [x] Instant updates with IMAP IDLE
  - [x] Multiple folders and syncing only selected files (instead of subfolders)
  - [x] ~~OAuth2 for Gmail~~ (decided not to support it; see chapter 9 of the development spec for the reasons)
  - [x] MSIX packaging (distributed through the Microsoft Store)

## Limitations

- Only plain text is supported. Notes with images, attachments, checklists, or tables are treated as read-only and are never overwritten
- While you edit a note, the iPhone saves a new version every few seconds and only removes the label from the old version, so old versions pile up in Gmail's All Mail. The same happens to notes deleted on the iPhone. Gmail settings cannot prevent this, and NoteBridge never touches anything outside the folder it syncs, so it does not clean them up (old versions created when NoteBridge updates a note are moved to the trash)
- Gmail does not support push on iOS, so changes reach the iPhone according to the Fetch New Data setting, or when you open the Notes app
