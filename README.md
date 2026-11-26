# TuckIn

[https://github.com/nihongi/tuckin/](https://github.com/nihongi/tuckin/)

[English](#english) | [日本語](#日本語)

## English

TuckIn is a file manager for Windows. Open as many folder windows as you like inside one main window (MDI), each with a folder tree on the left and the folder's contents on the right, and line them up side by side or in a grid. The interface is in Japanese.

<p align="center"><img src="docs/images/screenshot.png" width="880" alt="TuckIn with two folder windows side by side, each with a folder tree on the left and a compact list of files on the right"></p>

### Features

- **Many folder windows in one window**: open a folder window per task, and cascade them, tile them side by side or one above the other, or arrange them in a grid. The windows and the folders they show are restored the next time TuckIn starts.
- **Compact list**: files flow from top to bottom into columns, each with its icon, name, extension, size and date, so a whole folder fits on the screen. Choose 1 to 4 columns.
- **Copy paths**: copy the full paths or only the names of the selected files, one per line.
- **Find files by name**: search the folder selected in the tree, with or without its subfolders. Use wildcards (`*.cs`), part of a name (`report`) or several patterns (`*.js;*.ts`). Results appear while the search runs. The places and names you searched are remembered.
- **Copy, move, delete and rename the way Windows does**: TuckIn uses Windows' own file operations, so the progress, "Replace or skip" and administrator prompts are the familiar Windows ones, deleting goes to the Recycle Bin, and cut, copy and paste work with File Explorer in both directions.
- **Drag and drop**: drop files on a folder window, on a folder in the list or on a folder in the tree. On the same drive they are moved and to another drive copied; hold Ctrl to copy or Shift to move.
- **Favorite folders**: register the folders you use often in the よく使うフォルダ menu and go to the first nine with Ctrl+1 to Ctrl+9.
- **Nothing to install**: a single executable that includes everything it needs (.NET too). No installer, no background service and no network connection.

### Download

- **Microsoft Store**: coming soon.
- **GitHub**: download `TuckIn-x.y.z-win-x64.exe` from this repository's [Releases page](https://github.com/nihongi/tuckin/releases) (about 50 MB, .NET included). No installation is needed; just run it. The file is not code-signed, so Windows SmartScreen may show a warning; choose "More info" → "Run anyway". The file is published only on the Releases page, and a file with this name from anywhere else is not from this project. The Releases page shows the SHA-256 of the file, so you can check a download with `Get-FileHash <file>` in PowerShell.

TuckIn runs on 64-bit Windows 10 and 11.

### Usage

| Action | Key |
|---|---|
| New folder window / close the window | `Ctrl+N` / `Ctrl+W` |
| Open the selected item | `Enter` (or double-click) |
| Up one folder | `Backspace` or `Alt+↑` |
| Select or unselect the item at the cursor | `Space` |
| Select all | `Ctrl+A` |
| Jump to a name | type its first letters |
| Cut / copy / paste files | `Ctrl+X` / `Ctrl+C` / `Ctrl+V` |
| Copy full paths / names of the selected items | `Ctrl+Shift+C` / `Ctrl+Alt+C` |
| New folder | `Ctrl+Shift+N` |
| Rename | `F2` |
| Delete (to the Recycle Bin) / delete permanently | `Delete` / `Shift+Delete` |
| Refresh | `F5` |
| Find files by name | `Ctrl+F` |
| Add the folder shown to favorites | `Ctrl+D` |
| Go to favorite 1–9 | `Ctrl+1` – `Ctrl+9` (Shift+click in the menu opens a new window) |

- Arranging windows (cascade, tile, grid) is in the ウィンドウ menu, and the number of list columns in 表示 → 列数.
- Right-click an item, empty space in the list or a folder in the tree for the commands that apply there.
- Read-only folders such as Documents are shown in green, and hidden items in gray. Items that are both hidden and system files (protected Windows files) are not shown, as in File Explorer.

### Settings

Window positions, the open folders, the search history and favorite folders are saved in `%APPDATA%\TuckIn\settings.json`. Delete that folder to start fresh.

Command line: `TuckIn.exe [--data-dir <folder>] [folder ...]`. Folders given on the command line are opened instead of the saved windows. `--data-dir` keeps the settings in another folder.

### Building it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet build src/TuckIn/TuckIn.csproj
dotnet publish src/TuckIn/TuckIn.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o publish
```

The icon is drawn by `tools/IconGen`. After changing the artwork there, run `dotnet run --project tools/IconGen -- assets` to write `assets/TuckIn.svg`, `assets/TuckIn.ico` and the images for the MSIX package again.

### Privacy

TuckIn does not connect to the network and does not collect any data. Everything it saves stays in the settings file above.

### How it is made

TuckIn is written in C# with Windows Forms on .NET 10. This program was created with the help of Claude Code.

### License

TuckIn is released under the MIT License. See [LICENSE](LICENSE) for the full text.

Copyright (c) 2026 Nobuyoshi NIHONGI

The executable on the Releases page also contains the .NET runtime and Windows Forms, which are released by the .NET Foundation under the MIT License ([.NET runtime](https://github.com/dotnet/runtime/blob/main/LICENSE.TXT), [Windows Forms](https://github.com/dotnet/winforms/blob/main/LICENSE.TXT); their third-party notices are in the same repositories).

---

## 日本語

TuckIn は Windows 用のファイルマネージャーです。1つのメインウィンドウの中に、フォルダのウィンドウ(MDI の子ウィンドウ)をいくつでも開けます。それぞれ左にフォルダツリー、右にフォルダの中身を表示し、横に並べたり格子状に並べたりできます。

<p align="center"><img src="docs/images/screenshot.png" width="880" alt="2つのフォルダウィンドウを左右に並べた TuckIn。それぞれ左にフォルダツリー、右にファイルの一覧"></p>

### 特長

- **1つのウィンドウに、フォルダのウィンドウをいくつでも**: 作業ごとにフォルダのウィンドウを開き、重ねて表示・上下に並べる・左右に並べる・格子状に並べる、で整列できます。開いていたウィンドウとフォルダは、次に起動したときに元に戻ります。
- **一覧性の高い表示**: ファイルは上から下へ並び、端まで来ると次の列へ折り返します。各項目にアイコン・名前・拡張子・サイズ・日時が並ぶので、フォルダの中身を1画面で見渡せます。列数は1〜4列から選べます。
- **パスのコピー**: 選んだファイルのフルパス、またはファイル名だけを、1行に1つずつコピーします。
- **ファイル名で検索**: ツリーで選んでいるフォルダから、サブフォルダを含めるかどうかを選んで探します。ワイルドカード(`*.cs`)、名前の一部(`report`)、複数の指定(`*.js;*.ts`)が使えます。見つかったものから順に一覧に出ます。検索した場所と名前は履歴に残ります。
- **コピー・移動・削除・名前の変更は Windows の処理で**: Windows 自身のファイル操作を使うので、進行状況や「ファイルの置換またはスキップ」、管理者権限の確認は見慣れた Windows のダイアログで出ます。削除はごみ箱へ移します。切り取り・コピー・貼り付けは、エクスプローラーとの間でもやり取りできます。
- **ドラッグ&ドロップ**: フォルダのウィンドウ、一覧の中のフォルダ、ツリーのフォルダにドロップできます。同じドライブなら移動、別のドライブならコピーになり、Ctrl を押しながらだとコピー、Shift を押しながらだと移動します。
- **よく使うフォルダ**: よく使うフォルダをメニューに登録し、上から9つまでは Ctrl+1〜Ctrl+9 で移動できます。
- **インストール不要**: 必要なもの(.NET を含む)をすべて収めた実行ファイル1つだけです。インストーラーも常駐するサービスもなく、ネットワークにも接続しません。

### ダウンロード

- **Microsoft Store**: 準備中です。
- **GitHub**: このリポジトリの [Releases のページ](https://github.com/nihongi/tuckin/releases)から `TuckIn-x.y.z-win-x64.exe`(約 50 MB、.NET を含む)をダウンロードします。インストールは不要で、そのまま実行できます。コード署名をしていないので、Windows の SmartScreen が警告を出すことがあります。そのときは「詳細情報」→「実行」を選んでください。ファイルは Releases のページだけで公開していて、ほかの場所にある同じ名前のファイルは、このプロジェクトのものではありません。Releases のページにファイルの SHA-256 が出ているので、PowerShell の `Get-FileHash <ファイル>` で、ダウンロードしたファイルと同じか確かめられます。

動作環境は、64 ビット版の Windows 10 と Windows 11 です。

### 使い方

| 操作 | キー |
|---|---|
| 新しいフォルダのウィンドウ / ウィンドウを閉じる | `Ctrl+N` / `Ctrl+W` |
| 選んだ項目を開く | `Enter`(またはダブルクリック) |
| 上のフォルダへ | `Backspace` または `Alt+↑` |
| カーソルの項目の選択を切り替える | `Space` |
| すべて選択 | `Ctrl+A` |
| 名前の先頭へ移動 | 名前の最初の文字を入力 |
| ファイルの切り取り / コピー / 貼り付け | `Ctrl+X` / `Ctrl+C` / `Ctrl+V` |
| 選んだ項目のフルパス / ファイル名をコピー | `Ctrl+Shift+C` / `Ctrl+Alt+C` |
| 新しいフォルダを作成 | `Ctrl+Shift+N` |
| 名前の変更 | `F2` |
| 削除(ごみ箱へ) / 完全に削除 | `Delete` / `Shift+Delete` |
| 最新の情報に更新 | `F5` |
| ファイル名で検索 | `Ctrl+F` |
| 表示中のフォルダをよく使うフォルダに登録 | `Ctrl+D` |
| よく使うフォルダの 1〜9 番目へ移動 | `Ctrl+1` 〜 `Ctrl+9`(メニューで Shift を押しながら選ぶと新しいウィンドウで開きます) |

- ウィンドウの整列(重ねて表示、上下・左右に並べる、格子状に並べる)は「ウィンドウ」メニュー、一覧の列数は「表示」→「列数」にあります。
- 項目、一覧の空いている所、ツリーのフォルダを右クリックすると、そこで使える操作が出ます。
- ドキュメントなどの読み取り専用のフォルダは緑、隠しファイルは灰色で表示します。隠しファイルでありシステムファイルでもある項目(保護された Windows のファイル)は、エクスプローラーと同じく表示しません。

### 設定

ウィンドウの位置、開いていたフォルダ、検索の履歴、よく使うフォルダは `%APPDATA%\TuckIn\settings.json` に保存します。最初の状態に戻すときは、このフォルダを削除してください。

コマンドライン: `TuckIn.exe [--data-dir <フォルダ>] [フォルダ ...]`。フォルダを指定すると、保存したウィンドウの代わりにそのフォルダを開きます。`--data-dir` を付けると、設定を別のフォルダに保存します。

### 自分でビルドする

[.NET 10 SDK](https://dotnet.microsoft.com/download) が必要です。

```
dotnet build src/TuckIn/TuckIn.csproj
dotnet publish src/TuckIn/TuckIn.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o publish
```

アイコンは `tools/IconGen` で描いています。絵を変えたら `dotnet run --project tools/IconGen -- assets` を実行すると、`assets/TuckIn.svg`、`assets/TuckIn.ico`、MSIX パッケージ用の画像を作り直します。

### プライバシー

TuckIn はネットワークに接続せず、データを集めることもありません。保存するのは、上の設定ファイルの内容だけです。

### 作り方について

TuckIn は C# と Windows Forms(.NET 10)で作っています。このプログラムは Claude Code の助けを借りて作りました。

### ライセンス

TuckIn は MIT ライセンスで公開しています。全文は [LICENSE](LICENSE) を見てください。

Copyright (c) 2026 Nobuyoshi NIHONGI

Releases のページの実行ファイルには、.NET の実行環境と Windows Forms も入っています。これらは .NET Foundation が MIT ライセンスで公開しています([.NET の実行環境](https://github.com/dotnet/runtime/blob/main/LICENSE.TXT)、[Windows Forms](https://github.com/dotnet/winforms/blob/main/LICENSE.TXT)。それぞれが使っている他のソフトウェアの表示も、同じリポジトリにあります)。
