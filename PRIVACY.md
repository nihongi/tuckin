# TuckIn プライバシーポリシー / Privacy Policy

[日本語](#日本語) | [English](#english)

## 日本語

最終更新日: 2026年11月28日

このポリシーは、Windows のファイルマネージャー TuckIn のすべての配布版(Microsoft Store 版と、GitHub で公開しているインストーラー版・ポータブル版)に適用されます。

### 概要

TuckIn は、あなたのファイルや個人情報を集めたり、送ったり、共有したりしません。アカウント、広告、利用状況の分析はありません。

### ファイルと設定

- TuckIn は、あなたが操作したときにだけ、ファイルやフォルダの表示・コピー・移動・削除・名前の変更を行います。ファイルの中身を読み取って保存したり、どこかに送ったりすることはありません。
- コピー・移動・削除・名前の変更には Windows 自身の機能を使います。削除したものは Windows のごみ箱に移ります。
- ツリーに追加したネットワーク上のコンピューターと、その共有フォルダには、あなたが開いたときだけ、Windows のファイル共有の仕組みでアクセスします。ユーザー名とパスワードは Windows の入力画面に入力し、TuckIn がそれを見たり保存したりすることはありません。追加したコンピューターの名前は、設定ファイルに保存します。
- ウィンドウの位置、開いていたフォルダ、検索の履歴、よく使うフォルダ、表示や言語の設定は、あなたのパソコンの設定ファイル(settings.json)に保存します。置き場所は、インストーラー版では `%APPDATA%\TuckIn`、ポータブル版では exe と同じフォルダの `TuckIn Data`(書き込めないときは `%APPDATA%\TuckIn Portable`)、Microsoft Store 版では `%APPDATA%\TuckIn` か、Windows がアプリ用に用意するフォルダです。この設定ファイルがパソコンの外に送られることはありません。

### インターネットへの接続

- **Microsoft Store 版**: インターネットに接続することはありません。更新は Microsoft Store が配信します。
- **インストーラー版とポータブル版(GitHub で公開している版)**: 新しい版があるかを確かめるために、起動したとき(「ヘルプ」→「起動時に更新を確認する」で止められます)と、「ヘルプ」→「更新を確認」を選んだときに、`https://api.github.com/repos/nihongi/tuckin/releases/latest` を読みます。比べるのは版の番号だけで、あなたやあなたのファイルについての情報は送りません。ふつうの Web の通信と同じく、GitHub には IP アドレスと、アプリの名前と版(`TuckIn/x.y.z`)が伝わります。この通信には [GitHub のプライバシーに関する声明](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement)が適用されます。
- このほかに接続するのは、あなたが選んだ更新を GitHub からダウンロードするときだけです。

### Microsoft Store

Microsoft Store から TuckIn を入手した場合、Microsoft は購入・インストール・利用についての情報を集めることがあり、開発者には、あなたを特定しない集計(インストール数やクラッシュの統計など)を提供することがあります。これには TuckIn ではなく、[Microsoft のプライバシーに関する声明](https://privacy.microsoft.com/privacystatement)が適用されます。

### お子様について

TuckIn は、お子様を含め、どなたの情報も集めません。

### このポリシーの変更

このポリシーを変更するときは、新しい日付を付けて、このアドレスで公開します。

### 連絡先

このポリシーについての質問は、[https://github.com/nihongi/tuckin/issues](https://github.com/nihongi/tuckin/issues) に issue を作ってください。

開発者: Nobuyoshi NIHONGI

---

## English

Last updated: November 28, 2026

This policy covers TuckIn, a file manager for Windows, in all its distributions: the Microsoft Store version and the installed and portable versions published on GitHub.

### Summary

TuckIn does not collect, send or share your files or any personal information. It has no accounts, no advertising and no analytics.

### Your files and settings

- TuckIn shows, copies, moves, deletes and renames files and folders only when you tell it to. It does not read the contents of your files to keep them, and does not send them anywhere.
- Copying, moving, deleting and renaming are done by Windows itself. Deleted items go to the Windows Recycle Bin.
- Network computers you add to the tree, and their shared folders, are reached only when you open them, through Windows' own file sharing. User names and passwords are typed into Windows' own prompt; TuckIn never sees or stores them. The names of the computers you add are saved in the settings file.
- Window positions, the open folders, the search history, favorite folders and the display and language settings are saved in a settings file on your computer (settings.json): in `%APPDATA%\TuckIn` for the installed version, in `TuckIn Data` next to the exe for the portable version (or `%APPDATA%\TuckIn Portable` if it cannot write there), and in `%APPDATA%\TuckIn` or a folder Windows keeps for the app for the Microsoft Store version. The settings file is never sent off your computer.

### Internet connections

- **Microsoft Store version**: TuckIn does not connect to the internet. Updates are delivered by the Microsoft Store.
- **Installed and portable versions (published on GitHub)**: to check for updates, TuckIn reads `https://api.github.com/repos/nihongi/tuckin/releases/latest` when it starts (this can be turned off with Help → Check for Updates at Startup) and when you choose Help → Check for Updates. Only the version numbers are compared. No information about you or your files is sent; as with any web request, GitHub receives your IP address and the app name and version (`TuckIn/x.y.z`). The [GitHub General Privacy Statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement) applies to that request.
- Apart from this, TuckIn connects to the internet only to download an update you chose, from GitHub.

### The Microsoft Store

When you get TuckIn from the Microsoft Store, Microsoft may collect information about the purchase, installation and use of the app, and may give the developer aggregated reports (such as the number of installations and crash statistics) that do not identify you. This is governed by the [Microsoft Privacy Statement](https://privacy.microsoft.com/privacystatement), not by TuckIn.

### Children

TuckIn does not collect information from anyone, including children.

### Changes to this policy

If this policy changes, the new version is published at this address with a new date.

### Contact

Questions about this policy: open an issue at [https://github.com/nihongi/tuckin/issues](https://github.com/nihongi/tuckin/issues).

Developer: Nobuyoshi NIHONGI
