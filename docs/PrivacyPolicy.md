# メモブリッジ（NoteBridge）プライバシーポリシー / Privacy Policy

[日本語](#日本語) | [English](#english)

## 日本語

制定日: 2026 年 12 月 8 日  
改定日: 2027 年 1 月 1 日

SystemAzmax（以下「開発者」）は、Windows 用アプリ「メモブリッジ」（英語名: NoteBridge、以下「本アプリ」）における
利用者の情報の取り扱いについて、次のとおり定めます。

### 収集する情報

本アプリは、利用者の個人情報を収集しません。
本アプリには、利用者の情報を開発者に送信する機能はありません。
広告の表示や、利用状況の収集（アクセス解析など）も行いません。

### Gmail との通信

本アプリは、利用者が設定した Gmail アカウントと、PC のフォルダーのテキストファイルを同期するアプリです。
同期のため、Google の IMAP サーバー（`imap.gmail.com`）に暗号化した通信（SSL/TLS）で接続し、次のことを行います。

- 利用者が設定した Gmail のアドレスとアプリパスワードで、Gmail にサインインします
- 利用者が設定したメモのフォルダー（例: `Notes/フォルダー名`。5 つまで設定できます）にあるメモを読み取ります
- 同期フォルダーのテキストファイルの内容を、組にしたメモのフォルダーにメモとして書き込みます
- メモのフォルダーを選んだり探したりするためと、メモの古い版を移すゴミ箱を探すために、Gmail のフォルダー（ラベル）の名前の一覧を読み取ります
- 設定の画面で「新しいフォルダー...」を使った場合に、Gmail の `Notes` の下にフォルダーを作ります
- メモを更新したときの古い版と、削除したファイルに対応するメモ（設定でオンにした場合）を、Gmail のゴミ箱へ移します

設定したフォルダーの外のメールやメモには、読み取りも書き込みもしません。
Gmail に送ったメモは Google のサービスで扱われ、[Google プライバシー ポリシー](https://policies.google.com/privacy) に従って取り扱われます。
開発者がこれらにアクセスすることはできません。

### PC に保存する情報

本アプリは、動作に必要な次の情報を、利用者の PC の中に保存します。
これらが開発者に送信されることはありません。

- 設定（同期するフォルダー、Gmail のアドレス、メモのフォルダー、同期の間隔など）。`%LOCALAPPDATA%\Packages` の中の、メモブリッジのパッケージのフォルダー（名前に `NoteBridge_` を含みます）の `LocalState` フォルダー（以下「データのフォルダー」）の `settings.json` に保存します
- Gmail のアプリパスワード。Windows の資格情報マネージャーに保存します（設定ファイルやログには書きません）
- ファイルとメモの対応付け（ファイルの場所、メモの識別子、内容のハッシュ値など）と、同期の対象（同期するフォルダー、Gmail のアドレス、メモのフォルダー）。同期するフォルダーごとに、データのフォルダーの中の `state` フォルダーに保存します
- 動作の記録（ログ）。同期したファイルの場所、メモのタイトルとフォルダーの名前、Gmail のアドレス、エラーの内容などが記録されます（メモの本文とパスワードは記録しません）。ファイルの場所には Windows のユーザー名を含むことがあります。データのフォルダーの中の `logs` フォルダーに保存します
- 上書きする前のファイルと、iPhone で削除されたメモのファイル。同期フォルダーの中の `.notebridge` フォルダーに保存します
- 「Windows にサインインしたら起動する」をオンにした場合は、Windows のスタートアップ アプリへの登録

データのフォルダーの情報（設定、ファイルとメモの対応付け、ログ）と、スタートアップ アプリへの登録は、本アプリをアンインストールすると削除されます。
アプリパスワードと、同期フォルダーの中の `.notebridge` フォルダーは、アンインストールしても削除されません。
削除する方法は、[使い方ガイド](UserGuide_ja.md#4-アンインストール) に書いています。

### ボタンで開くページ

設定の画面の「アプリの情報」にある次のボタンを押すと、Web ブラウザーや Microsoft Store アプリでページを開きます。
ボタンを押さないかぎり、本アプリがこれらのページを開くことはありません。

- 「使い方」「リリースノート」: GitHub のページ
- 「ほかのアプリ」: 開発者の Web サイト（systemazmax.com）。表示の言語が日本語以外のときは、Microsoft Store の Web ページ
- 「アプリを評価する」: Microsoft Store の評価とレビューの画面

本アプリが、設定やメモなどの利用者の情報をこれらのページに渡すことはありません。
開いたページでの情報の取り扱いは、それぞれのサイトやサービスの方針に従います。
開発者の Web サイトでは、Google アナリティクスなどのアクセス解析を使っています。

### Microsoft の製品が扱う情報

Windows など、Microsoft の製品やサービスが扱う情報は、
[Microsoft のプライバシーに関する声明](https://privacy.microsoft.com/privacystatement) に従って取り扱われます。

### このプライバシーポリシーの変更

このプライバシーポリシーを変更する場合は、このページで公開します。

### お問い合わせ

本アプリやこのプライバシーポリシーについてのお問い合わせは、
[GitHub Issues](https://github.com/SystemAzmax/NoteBridge/issues) でお受けします。

---

## English

Effective date: December 8, 2026  
Last updated: January 1, 2027

This privacy policy describes how SystemAzmax (the "developer") handles user information
in NoteBridge (Japanese name: メモブリッジ; the "app"), an app for Windows.

### Information We Collect

The app does not collect personal information.
The app has no feature that sends user information to the developer.
The app does not show ads or collect usage data (such as analytics).

### Communication with Gmail

The app syncs text files in a folder on your PC with the Gmail account you set up.
To sync, it connects to Google's IMAP server (`imap.gmail.com`) over an encrypted connection (SSL/TLS) and does the following:

- Signs in to Gmail with the Gmail address and app password you set up
- Reads the notes in the notes folders you set up (for example, `Notes/folder name`; you can set up to five)
- Writes the contents of the text files in each sync folder to the notes folder paired with it, as notes
- Reads the list of the names of your Gmail folders (labels), so that you can choose a notes folder, and so that the app can find that folder and the Gmail trash
- Creates a folder under `Notes` in Gmail if you use "New folder..." in the Settings window
- Moves old versions of notes it updates, and notes whose files you deleted (if you turn this on in the settings), to the Gmail trash

The app does not read or write any mail or notes outside the folders you set up.
Notes sent to Gmail are handled by Google's services in accordance with the [Google Privacy Policy](https://policies.google.com/privacy).
The developer cannot access them.

### Information Stored on Your PC

The app stores the following information on your PC so that it can work.
This information is never sent to the developer.

- Settings (sync folder, Gmail address, notes folder, sync interval, and so on), stored in `settings.json` in the `LocalState` folder in NoteBridge's package folder (its name contains `NoteBridge_`) in `%LOCALAPPDATA%\Packages` (the "data folder" below)
- Your Gmail app password, stored in Windows Credential Manager (it is never written to the settings file or logs)
- The mapping between files and notes (file locations, note identifiers, hashes of the contents, and so on) and the sync target (sync folder, Gmail address, and notes folder), stored for each sync folder in the `state` folder in the data folder
- Activity logs. A log includes the locations of synced files, the titles and folder names of notes, your Gmail address, error details, and so on (it never includes note contents or passwords). File locations may contain your Windows user name. Logs are stored in the `logs` folder in the data folder
- Previous versions of files before they are overwritten, and files of notes deleted on iPhone, stored in the `.notebridge` folder inside the sync folder
- If you turn on "Start when you sign in to Windows", a registration in Windows startup apps

The information in the data folder (settings, the mapping between files and notes, and logs) and the startup registration are deleted when you uninstall the app.
The app password and the `.notebridge` folder inside the sync folder are not deleted when you uninstall the app.
To delete them, see the [User Guide](UserGuide.md#4-uninstall).

### Pages Opened from the App

The following buttons under "App information" in the Settings window open a page in your web browser or the Microsoft Store app.
The app never opens these pages unless you select a button.

- "User guide" and "Release notes": pages on GitHub
- "More apps": a Microsoft Store web page, or the developer's website (systemazmax.com) if the display language is Japanese
- "Rate this app": the ratings and reviews page in the Microsoft Store

The app does not pass user information, such as your settings or notes, to these pages.
Information on the pages you open is handled in accordance with the policies of each site or service.
The developer's website uses analytics services such as Google Analytics.

### Information Handled by Microsoft Products

Information handled by Microsoft products and services, such as Windows,
is handled in accordance with the [Microsoft Privacy Statement](https://privacy.microsoft.com/privacystatement).

### Changes to This Privacy Policy

If we change this privacy policy, we will publish the changes on this page.

### Contact

For questions about the app or this privacy policy, please use
[GitHub Issues](https://github.com/SystemAzmax/NoteBridge/issues).
