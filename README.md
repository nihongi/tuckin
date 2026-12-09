# TuckIn

[https://github.com/nihongi/tuckin/](https://github.com/nihongi/tuckin/)

[日本語](#日本語) | [English](#english)

## 日本語

TuckIn は Windows 用のファイルマネージャーです。1つのメインウィンドウの中に、フォルダのウィンドウ(MDI の子ウィンドウ)をいくつでも開けます。それぞれ左にフォルダツリー、右にフォルダの中身を表示し、横に並べたり格子状に並べたりできます。画面は日本語と英語に対応しています。

<p align="center"><img src="docs/images/screenshot.png" width="880" alt="2つのフォルダウィンドウを左右に並べた TuckIn。それぞれ左にフォルダツリー、右にファイルの一覧。左のウィンドウは、ツリーに出したネットワークのコンピューター(localhost)の共有フォルダを表示している"></p>

### 特長

- **1つのウィンドウに、フォルダのウィンドウをいくつでも**: 作業ごとにフォルダのウィンドウを開き、重ねて表示・上下に並べる・左右に並べる・格子状に並べる、で整列できます。開いていたウィンドウとフォルダは、次に起動したときに元に戻ります。ウィンドウの組み合わせに名前を付けて保存し、あとで戻すこともできます。
- **一覧性の高い表示**: ファイルは上から下へ並び、端まで来ると次の列へ折り返します。各項目にアイコン・名前・拡張子・サイズ・日時が並ぶので、フォルダの中身を1画面で見渡せます。列数は1〜4列から選べます。名前・拡張子・サイズ・更新日時で並べ替えられ、並び順はウィンドウごとに覚えます。
- **フォルダとファイルの数と合計サイズ**: ステータスバーに、一覧または選んでいるもののフォルダとファイルの数と、そのファイルの合計サイズを表示します。
- **隠しファイルの表示を切り替え**: 隠しファイルと、保護されたシステムファイルを表示するかどうかを、メニューですぐに切り替えられます。
- **パスのコピー**: 選んだファイルのフルパス、またはファイル名だけを、1行に1つずつコピーします。
- **ファイル名で検索**: ツリーで選んでいるフォルダから、サブフォルダを含めるかどうかを選んで探します。ワイルドカード(`*.cs`)、名前の一部(`report`)、複数の指定(`*.js;*.ts`)が使えます。見つかったものから順に一覧に出ます。検索した場所と名前は履歴に残ります。
- **コピー・移動・削除・名前の変更は Windows の処理で**: Windows 自身のファイル操作を使うので、進行状況や「ファイルの置換またはスキップ」、管理者権限の確認は見慣れた Windows のダイアログで出ます。削除はごみ箱へ移します。切り取り・コピー・貼り付けは、エクスプローラーとの間でもやり取りできます。進み具合は、関係するフォルダのウィンドウとタスクバーにも表示します。フォルダのウィンドウに出る帯は、「表示」→「進み具合の帯」で、出さない・長くかかるときだけ・いつも出す、から選べます。
- **ドラッグ&ドロップ**: 一覧の項目とツリーのフォルダをドラッグして、フォルダのウィンドウ、一覧の中のフォルダ、ツリーのフォルダ、エクスプローラーにドロップできます。同じドライブなら移動、別のドライブならコピーになり、Ctrl を押しながらだとコピー、Shift を押しながらだと移動します。
- **よく使うフォルダ**: よく使うフォルダをメニューに登録し、上から9つまでは Ctrl+1〜Ctrl+9 で移動できます。「整理」で名前を付けると名前で、付けないときはフルパスでメニューに出ます(長いパスは中間を「...」にします)。

### ダウンロード

TuckIn には3つの版があります。中身は同じで、インストールのしかた、更新のしかた、設定の保存先が違います。

| | インストーラー版 | ポータブル版 | Microsoft Store 版 |
|---|---|---|---|
| 入手先 | GitHub(`TuckIn-x.y.z-setup.exe`、約 35 MB) | GitHub(`TuckIn-x.y.z-portable.exe`、約 50 MB) | [Microsoft Store](https://apps.microsoft.com/detail/9nv5szbjp1bs) |
| インストール | 必要(管理者の権限は不要) | 不要。exe を置いたフォルダで動きます | Microsoft Store から |
| 設定の保存先 | `%APPDATA%\TuckIn` | exe と同じフォルダの `TuckIn Data` | `%APPDATA%\TuckIn` |
| 更新 | TuckIn の中で確認して、そのまま更新できます | TuckIn の中で確認して、新しい exe をダウンロードできます | Microsoft Store が更新します |

- GitHub の版は、このリポジトリの [Releases のページ](https://github.com/nihongi/tuckin/releases)からダウンロードします。どちらも .NET を含んでいるので、ほかに入れるものはありません。
- コード署名をしていないので、Windows の SmartScreen が警告を出すことがあります。そのときは「詳細情報」→「実行」を選んでください。ファイルは Releases のページだけで公開していて、ほかの場所にある同じ名前のファイルは、このプロジェクトのものではありません。Releases のページにファイルの SHA-256 が出ているので、PowerShell の `Get-FileHash <ファイル>` で、ダウンロードしたファイルと同じか確かめられます。
- **インストーラー版**: ふつうは自分のユーザーだけにインストールします(`%LOCALAPPDATA%\Programs\TuckIn`)。最初の画面で、すべてのユーザーにインストールすることも選べます(Program Files に入ります。Windows が許可を求めます)。インストーラーの画面は、Windows の言語に合わせて日本語か英語になります。アンインストールしても、設定(`%APPDATA%\TuckIn`)は残ります。
- **ポータブル版**: 初めて起動したときに、exe と同じフォルダに `TuckIn Data` を作ります。そのフォルダに書き込めないとき(Program Files の中など)は、`%APPDATA%\TuckIn Portable` を使います。0.2.0 までの TuckIn の設定(`%APPDATA%\TuckIn`)があれば、それをコピーしてから始めます(元の設定はそのまま残ります)。

動作環境は、64 ビット版の Windows 10 と Windows 11 です。

### 更新の確認

GitHub の版(インストーラー版とポータブル版)は、起動して数秒後に、GitHub に新しい版がないかを確認します。「ヘルプ」→「更新を確認」で、いつでも確認できます。

- 新しい版があるときだけ知らせます。「(版の番号)のことは今後知らせない」を選ぶと、その版のことは起動したときに知らせません。起動したときの確認は、「ヘルプ」→「起動時に更新を確認する」で止められます。
- **インストーラー版**: 「ダウンロードして更新」を選ぶと、新しいインストーラーをダウンロードしてから、「いま更新する」か「TuckIn を閉じるときに更新する」を選べます。いま更新すると、TuckIn を閉じて同じ場所に新しい版を入れ、起動し直します(開いていたウィンドウは元に戻ります)。すべてのユーザーにインストールしている場合は、Windows が許可を求めます。コピー・移動・削除の途中なら、終わるのを待ってから閉じます。
- **ポータブル版**: 「ダウンロード」を選ぶと、新しい版の exe(`TuckIn-x.y.z-portable.exe`)を、いまの exe と同じフォルダに保存します。「新しい版を起動」を選ぶと、この TuckIn を閉じて新しい版を起動します。同じ `TuckIn Data` を使うので、設定と開いていたウィンドウはそのまま引き継がれます。古い exe は、あとで削除してかまいません。
- ダウンロードの進み具合はステータスバーに出て、「中止」で止められます。ダウンロードするのは、GitHub のその版のリリースにあるファイルだけで、大きさと SHA-256 が GitHub に記録されているものと一致したときだけ使います。一致しなければ、ファイルを削除して何も実行しません。
- 確認のときに読むのは `https://api.github.com/repos/nihongi/tuckin/releases/latest` で、比べるのは版の番号だけです。あなたやあなたのファイルについての情報は送りません。ふつうの Web の通信と同じく、GitHub には IP アドレスと、アプリの名前と版(`TuckIn/x.y.z`)が伝わります。Windows のプロキシの設定(自動構成スクリプトを含む)を使います。
- Microsoft Store 版には更新の確認はなく、インターネットに接続することはありません。

### 使い方

| 操作 | キー |
|---|---|
| 新しいフォルダのウィンドウ / ウィンドウを閉じる | `Ctrl+N` / `Ctrl+W` |
| 選んだ項目を開く | `Enter`(またはダブルクリック) |
| 上のフォルダへ | `Backspace` または `Alt+↑` |
| ドライブの一番上へ(共有フォルダの中では、そのコンピューターへ) | `Ctrl+¥`(英語配列のキーボードでは `Ctrl+\`) |
| カーソルの項目の選択を切り替える | `Space` |
| すべて選択 | `Ctrl+A` |
| 名前の先頭へ移動 | 名前の最初の文字を入力 |
| ファイルの切り取り / コピー / 貼り付け | `Ctrl+X` / `Ctrl+C` / `Ctrl+V` |
| 選んだ項目のフルパス / ファイル名をコピー | `Ctrl+Shift+C` / `Ctrl+Alt+C` |
| 新しいフォルダを作成 | `Ctrl+Shift+N` |
| 名前の変更 | `F2` |
| 削除(ごみ箱へ) / 完全に削除 | `Delete` / `Shift+Delete` |
| 最新の情報に更新 | `F5` |
| 隠しファイルを表示する / しない | `Ctrl+H` |
| ファイル名で検索 | `Ctrl+F` |
| 表示中のフォルダをよく使うフォルダに登録 | `Ctrl+D` |
| よく使うフォルダの 1〜9 番目へ移動 | `Ctrl+1` 〜 `Ctrl+9`(メニューで Shift を押しながら選ぶと新しいウィンドウで開きます) |

- ウィンドウの整列(重ねて表示、上下・左右に並べる、格子状に並べる)は「ウィンドウ」メニュー、一覧の並べ替えと列数は「表示」メニューにあります。
- 「ウィンドウ」→「配置」→「今の配置を保存」で、開いているフォルダのウィンドウ(フォルダ、位置と大きさ、並べ替えなど)に名前を付けて保存できます。保存した配置は同じメニューに並び、選ぶと、今のフォルダのウィンドウを閉じて、保存したときのウィンドウを開き直します(検索結果のウィンドウはそのまま残ります)。名前の変更・並べ替え・削除は「配置の整理」で行います。
- 「ウィンドウ」→「メインウィンドウの位置を既定にする」で、今のメインウィンドウの位置と大きさを覚えます。動かしたあとでも、「メインウィンドウを既定の位置に戻す」で戻せます。起動したときは、今までどおり、前に終了したときの位置で開きます。
- 「表示」→「常に手前に表示」で、TuckIn をほかのアプリのウィンドウより手前に表示します。TuckIn から開いたプロパティなどの画面も、TuckIn の手前に出ます。
- ファイルやフォルダ(一覧の項目、ツリーのフォルダ、検索結果)を右クリックすると、エクスプローラーと同じメニューが出ます。「開く」「プログラムから開く」「送る」「プロパティ」や、ほかのアプリが加えた項目も使えます。その上に、TuckIn の操作(新しいウィンドウで開く、フルパスやファイル名のコピー、よく使うフォルダに登録、エクスプローラーで表示)が並びます。フォルダの「開く」は TuckIn の中で開き、「名前の変更」「削除」「切り取り」「コピー」「貼り付け」は TuckIn の操作として行います。Windows 11 では、エクスプローラーの「その他のオプションを確認」で出るメニューと同じものです。検索結果で違うフォルダのものを一緒に選んだときは、TuckIn のメニューだけが出ます。
- 名前を変えるとき、先頭と末尾の半角スペースは、エクスプローラーと同じく取り除きます。そのため、先頭や末尾に半角スペースがある名前は付けられません。全角スペースはそのまま残ります。
- ほかのアプリで作られた、先頭や末尾に半角スペースがある名前(「 資料」など)は、そのスペースを消して「資料」にできます。この変更は Windows のファイル操作では「送り側と受け側のファイル名が同じです」と断られるので、TuckIn が直接名前を変えます。そのため、エクスプローラーの「元に戻す」では戻せません。
- 一覧の空いている所を右クリックすると、貼り付け、新しいフォルダの作成、並べ替えなどの TuckIn のメニューが出ます。
- 「ファイル」→「コマンド プロンプトを開く」「PowerShell を開く」で、表示中のフォルダでコマンド プロンプトや PowerShell を開けます。一覧の空いている所やツリーのフォルダを右クリックしても開けます(ツリーではそのフォルダで開きます)。検索結果のウィンドウでは、選んでいるものがあるフォルダで開きます。PowerShell 7 が入っていればそれを、なければ Windows PowerShell を使います。起動するターミナル アプリは、Windows のシステム設定に従います。
- 「ファイル」→「ネットワークのコンピューターを追加」で、ネットワーク上のコンピューター(NAS やほかのパソコン)をツリーのドライブの下に出せます。コンピューター名(`NAS` や `\\192.168.1.10`)を入力するか、エクスプローラーの「ネットワーク」から作ったショートカットを入力欄にドロップします。コンピューターを開くと共有フォルダの一覧が出て、そこから先はドライブと同じように使えます。ユーザー名とパスワードが必要なときは、Windows の入力画面が出ます。コンピューターの一覧では、共有フォルダの切り取り・名前の変更・削除や、新しいフォルダの作成・貼り付けはできません。共有フォルダにはごみ箱がないので、削除は完全な削除になります。ツリーのコンピューターを右クリックして「ツリーから外す」で、一覧から外せます。
- 「表示」→「ツリーをすべて折りたたむ」(ツリーの右クリックのメニューにもあります)で、ツリーで開いたフォルダを閉じます。表示中のフォルダまでの道筋だけは開いたまま残ります。
- USB メモリなどのドライブをつなぐと、開いているすべてのウィンドウのツリーに出ます。外すとツリーから消えます。表示中のフォルダがあるドライブを外したときは、ホームフォルダ(ツリーのいちばん上の、ユーザー名のフォルダ)を表示し、ステータスバーに「E: が取り外されました」のように出ます。フォルダを表示している間も、Windows の「取り出す」や「ハードウェアを安全に取り外してメディアを取り出す」で、そのドライブを取り外せます。
- 「ファイル」→「ごみ箱の整理」で、ドライブごとのごみ箱の大きさと、Windows に設定されている最大サイズを見比べられます。ごみ箱は最大サイズを超えてたまることがあります。超えているドライブを選んで実行すると、確認のあと、古いものから最大サイズ内に収まるまで完全に削除します(元に戻せません)。自動では動かず、1回に1つのドライブだけを整理します。
- ドキュメントなどの読み取り専用のフォルダは緑、隠しファイルは灰色で表示します。
- 「表示」→「隠しファイルを表示」と「保護されたシステムファイルを表示」で、隠しファイルと、隠しファイルでありシステムファイルでもある項目(保護された Windows のファイル)を表示するかどうかを選べます。一覧の空いている所を右クリックしても選べます。最初は、エクスプローラーと同じく、隠しファイルは表示し、保護されたシステムファイルは表示しません。この設定は、すべてのウィンドウとファイル名の検索に効きます。
- ステータスバーの左端に、フォルダとファイルの数を、フォルダとファイルのアイコンを付けて表示します。何も選んでいないときは一覧にあるすべての数、選んでいるときは選んでいる数(「を選択」が付きます)です。その横に、数えたファイルの合計サイズが出ます(例: 「ファイルの合計 1.43 MB(1,500,005 バイト)」)。フォルダの中身のサイズは、数えるのに時間がかかることがあるので含めません。マウスを重ねると、「フォルダ 1 個、ファイル 2 個を選択」のように文字で出ます。
- 選択を解除するには、「編集」→「選択の解除」を選びます(一覧の空いている所をクリックしても解除できます)。
- ステータスバーの右端に、アクティブなウィンドウのフォルダがあるドライブの全容量・空き容量・使用率を表示します。横のバーは、エクスプローラーと同じく、使用率が 90% 以上になると赤くなります。マウスを重ねると、バイト単位の数が出ます。数秒ごとに更新します。
- 画面の言語は、「表示」→「言語 - Language」で「Windows に合わせる」「日本語」「English」から選べます。TuckIn を起動し直すと切り替わります。

### 設定

ウィンドウの位置、開いていたフォルダ、保存した配置、メインウィンドウの既定の位置、常に手前に表示、検索の履歴、よく使うフォルダ、ツリーに出すネットワークのコンピューター、隠しファイルの表示、言語、更新の確認の設定は、設定のフォルダ(上の「設定の保存先」)の `settings.json` に保存します。最初の状態に戻すときは、このフォルダを削除してください。設定のフォルダの場所は、「ヘルプ」→「バージョン情報」にも出ます。

コマンドライン: `TuckIn.exe [--data-dir <フォルダ>] [フォルダ ...]`。フォルダを指定すると、保存したウィンドウの代わりにそのフォルダを開きます。`--data-dir` を付けると、設定を別のフォルダに保存します。

### 自分でビルドする

[.NET 10 SDK](https://dotnet.microsoft.com/download) が必要です。

```
dotnet build src/TuckIn/TuckIn.csproj
```

リリースのファイル(インストーラーとポータブル版)は、`powershell -ExecutionPolicy Bypass -File tools\Build-Release.ps1` で `dist` に作ります。インストーラーを作るには [Inno Setup 6](https://jrsoftware.org/isinfo.php) が必要です(`winget install JRSoftware.InnoSetup`)。Microsoft Store のパッケージは `tools\Build-Msix.ps1` で作ります(Windows SDK が必要です)。

アイコンは `tools/IconGen` で描いています。絵を変えたら `dotnet run --project tools/IconGen -- assets` を実行すると、`assets/TuckIn.svg`、`assets/TuckIn.ico`、MSIX パッケージ用の画像を作り直します。

### プライバシー

TuckIn はデータを集めません。GitHub の版がインターネットに接続するのは、上の「更新の確認」と、あなたが選んだ更新のダウンロードのときだけです。Microsoft Store 版はインターネットに接続しません。詳しくは [プライバシーポリシー](PRIVACY.md) を見てください。

### 作り方について

TuckIn は C# と Windows Forms(.NET 10)で作っています。このプログラムは Claude Code の助けを借りて作りました。

### ライセンス

TuckIn は MIT ライセンスで公開しています。全文は [LICENSE](LICENSE) を見てください。

Copyright (c) 2026 Nobuyoshi NIHONGI

Releases のページの実行ファイルには、.NET の実行環境と Windows Forms も入っています。これらは .NET Foundation が MIT ライセンスで公開しています([.NET の実行環境](https://github.com/dotnet/runtime/blob/main/LICENSE.TXT)、[Windows Forms](https://github.com/dotnet/winforms/blob/main/LICENSE.TXT)。それぞれが使っている他のソフトウェアの表示も、同じリポジトリにあります)。インストーラーは [Inno Setup](https://jrsoftware.org/isinfo.php) で作っています。

---

## English

TuckIn is a file manager for Windows. Open as many folder windows as you like inside one main window (MDI), each with a folder tree on the left and the folder's contents on the right, and line them up side by side or in a grid. The interface is in English and Japanese.

<p align="center"><img src="docs/images/screenshot-en.png" width="880" alt="TuckIn with two folder windows side by side, each with a folder tree on the left and a compact list of files on the right. The left window shows a shared folder on a network computer (localhost) added to the tree"></p>

### Features

- **Many folder windows in one window**: open a folder window per task, and cascade them, tile them side by side or one above the other, or arrange them in a grid. The windows and the folders they show are restored the next time TuckIn starts. You can also save a set of windows by name and go back to it later.
- **Compact list**: files flow from top to bottom into columns, each with its icon, name, extension, size and date, so a whole folder fits on the screen. Choose 1 to 4 columns. Sort by name, extension, size or date modified; each window keeps its own order.
- **Counts and size**: the status bar shows how many folders and files are in the list or selected, and the total size of those files.
- **Hidden items at a click**: choose in the menu whether hidden items and protected system files are shown.
- **Copy paths**: copy the full paths or only the names of the selected files, one per line.
- **Find files by name**: search the folder selected in the tree, with or without its subfolders. Use wildcards (`*.cs`), part of a name (`report`) or several patterns (`*.js;*.ts`). Results appear while the search runs. The places and names you searched are remembered.
- **Copy, move, delete and rename the way Windows does**: TuckIn uses Windows' own file operations, so the progress, "Replace or skip" and administrator prompts are the familiar Windows ones, deleting goes to the Recycle Bin, and cut, copy and paste work with File Explorer in both directions. The progress also shows in the folder windows involved and on the taskbar button. Choose whether the folder windows show it as a banner under View → Progress Banners: never, only for long operations, or always.
- **Drag and drop**: drag items from the list or folders from the tree, and drop them on a folder window, on a folder in the list, on a folder in the tree or in File Explorer. On the same drive they are moved and to another drive copied; hold Ctrl to copy or Shift to move.
- **Favorite folders**: register the folders you use often in the Favorites menu and go to the first nine with Ctrl+1 to Ctrl+9. A folder shows in the menu by the name you give it in Organize, or by its full path when it has none (long paths lose folders in the middle, shown as "...").

### Download

TuckIn comes in three versions. The app is the same; they differ in how they are installed and updated, and where the settings are kept.

| | Installed version | Portable version | Microsoft Store version |
|---|---|---|---|
| Where to get it | GitHub (`TuckIn-x.y.z-setup.exe`, about 35 MB) | GitHub (`TuckIn-x.y.z-portable.exe`, about 50 MB) | [Microsoft Store](https://apps.microsoft.com/detail/9nv5szbjp1bs) |
| Installation | Needed (no administrator rights needed) | None; it runs from the folder you put it in | From the Microsoft Store |
| Settings | `%APPDATA%\TuckIn` | `TuckIn Data` next to the exe | `%APPDATA%\TuckIn` |
| Updates | Checked and installed from within TuckIn | Checked from within TuckIn, which downloads the new exe | By the Microsoft Store |

- Download the GitHub versions from this repository's [Releases page](https://github.com/nihongi/tuckin/releases). Both include .NET, so nothing else is needed.
- The files are not code-signed, so Windows SmartScreen may show a warning; choose "More info" → "Run anyway". The files are published only on the Releases page, and a file with these names from anywhere else is not from this project. The Releases page shows the SHA-256 of each file, so you can check a download with `Get-FileHash <file>` in PowerShell.
- **Installed version**: by default it is installed for you only (`%LOCALAPPDATA%\Programs\TuckIn`). On the first page you can choose to install it for all users instead (in Program Files; Windows asks for permission). The installer is in English or Japanese, following the language of Windows. Uninstalling keeps your settings (`%APPDATA%\TuckIn`).
- **Portable version**: the first time it runs, it creates `TuckIn Data` next to the exe. If it cannot write there (such as inside Program Files), it uses `%APPDATA%\TuckIn Portable`. If settings of TuckIn 0.2.0 or earlier exist (`%APPDATA%\TuckIn`), it starts from a copy of them (the originals stay where they are).

TuckIn runs on 64-bit Windows 10 and 11.

### Checking for updates

The GitHub versions (installed and portable) check GitHub for a newer version a few seconds after they start, and you can check at any time with Help → Check for Updates.

- You are told only when a newer version is available. Tick "Don't remind me about (version)" to skip that version at startup. To turn off the check at startup, clear Help → Check for Updates at Startup.
- **Installed version**: Download and Update downloads the new installer, then lets you choose Update Now or Update When TuckIn Closes. Update Now closes TuckIn, installs the new version in the same place and starts TuckIn again with the same windows open. If TuckIn is installed for all users, Windows asks for permission. During a copy, move or delete, TuckIn waits for it to finish before closing.
- **Portable version**: Download saves the new exe (`TuckIn-x.y.z-portable.exe`) in the same folder as the current one. Start the New Version closes this TuckIn and starts the new one, which uses the same `TuckIn Data`, so your settings and open windows carry over. You can delete the old exe afterwards.
- The download shows its progress in the status bar, with Cancel. TuckIn downloads only the file for that version from the release on GitHub, and uses it only if its size and SHA-256 match what GitHub records for the release; otherwise the file is deleted and nothing is run.
- The check reads `https://api.github.com/repos/nihongi/tuckin/releases/latest` and compares only the version number. Nothing about you or your files is sent; like any web request, GitHub sees your IP address and the app's name and version (`TuckIn/x.y.z`). The Windows proxy settings (including automatic configuration scripts) are used.
- The Microsoft Store version has no update check and does not connect to the internet.

### Usage

| Action | Key |
|---|---|
| New folder window / close the window | `Ctrl+N` / `Ctrl+W` |
| Open the selected item | `Enter` (or double-click) |
| Up one folder | `Backspace` or `Alt+↑` |
| Top of the drive (in a shared folder, the computer it is on) | `Ctrl+\` |
| Select or unselect the item at the cursor | `Space` |
| Select all | `Ctrl+A` |
| Jump to a name | type its first letters |
| Cut / copy / paste files | `Ctrl+X` / `Ctrl+C` / `Ctrl+V` |
| Copy full paths / names of the selected items | `Ctrl+Shift+C` / `Ctrl+Alt+C` |
| New folder | `Ctrl+Shift+N` |
| Rename | `F2` |
| Delete (to the Recycle Bin) / delete permanently | `Delete` / `Shift+Delete` |
| Refresh | `F5` |
| Show or hide hidden items | `Ctrl+H` |
| Find files by name | `Ctrl+F` |
| Add the folder shown to favorites | `Ctrl+D` |
| Go to favorite 1–9 | `Ctrl+1` – `Ctrl+9` (Shift+click in the menu opens a new window) |

- Arranging windows (cascade, tile, grid) is in the Window menu, and sorting and the number of list columns in the View menu.
- Window → Layouts → Save Current Layout saves the folder windows that are open (their folders, positions and sizes, sort order and so on) under a name. Saved layouts are listed on the same menu: choosing one closes the folder windows and opens the saved ones (search result windows stay open). Organize Layouts renames, reorders and removes them.
- Window → Set Main Window Position as Default remembers where the main window is and how big it is. After moving it, Restore Main Window to Default Position puts it back. TuckIn still starts where it was when it last closed.
- View → Always on Top keeps TuckIn in front of other apps' windows. Windows opened from TuckIn, such as Properties, also show in front of it.
- Right-click files and folders (items in the list, folders in the tree, search results) for the same menu as in File Explorer: Open, Open with, Send to, Properties and the items other apps add. TuckIn's own commands (Open in New Window, copying full paths or names, Add to Favorites, Show in Explorer) are above them. Open on a folder opens it in TuckIn, and Rename, Delete, Cut, Copy and Paste are done as TuckIn's own commands. In Windows 11 this is the menu File Explorer shows with "Show more options". When search results from different folders are selected together, only TuckIn's menu appears.
- When you rename, spaces at the start and end of the name are removed, as in File Explorer, so a name cannot start or end with a space. Ideographic (full-width) spaces are kept.
- A name that another app gave a leading or trailing space (" Notes", for example) can be renamed without it ("Notes"). Windows' file operations refuse this as "the source and destination file names are the same", so TuckIn renames it directly, and File Explorer's Undo cannot undo it.
- Right-click empty space in the list for TuckIn's menu: paste, new folder, sorting and more.
- File → Open Command Prompt / Open PowerShell opens Command Prompt or PowerShell in the folder shown. They are also on the menus for empty space in the list and for folders in the tree (which opens that folder). In a search results window they open the folder of the selected item. PowerShell 7 is used when it is installed, otherwise Windows PowerShell. The terminal app they open in follows Windows' system settings.
- File → Add a Network Computer puts a computer on the network (a NAS or another PC) in the tree below the drives. Type its name (`NAS` or `\\192.168.1.10`), or drop a shortcut made from File Explorer's Network on the box. Opening the computer lists its shared folders, which then work like drives. When a user name and password are needed, Windows asks for them. In a computer's list, shares cannot be cut, renamed or deleted, and nothing can be created or pasted. Shared folders have no Recycle Bin, so deleting there is permanent. Right-click the computer in the tree and choose Remove from the Tree to take it off.
- View → Collapse the Tree (also in the tree's right-click menu) closes the folders opened in the tree. The way down to the folder shown stays open.
- Plugging in a USB drive (or any other drive) adds it to the tree of every window, and removing it takes it off. When the drive of the folder shown is removed, the window shows the home folder (the one with your user name at the top of the tree) and the status bar says so, for example "E: was removed". A drive can be removed with Windows' Eject or Safely Remove Hardware even while a window shows a folder on it.
- File → Organize the Recycle Bin compares each drive's Recycle Bin with the maximum size set in Windows; a Recycle Bin can grow past it. Choose a drive that is over and, after you confirm, the oldest items are deleted permanently until the bin fits (this cannot be undone). It never runs on its own and handles one drive at a time.
- Read-only folders such as Documents are shown in green, and hidden items in gray.
- View → Show Hidden Items and Show Protected System Files choose whether hidden items, and items that are both hidden and system files (protected Windows files), are shown; they are also on the menu of empty space in the list. At first, as in File Explorer, hidden items are shown and protected system files are not. The setting applies to all windows and to the file name search.
- The left end of the status bar shows the number of folders and files, each beside a folder or file icon: all of those in the list when nothing is selected, or the selected ones (followed by "selected"). Next to them is the total size of the files counted (for example "Files total: 1.43 MB (1,500,005 bytes)"). The sizes of folders are not added up, as that can take a long time. Point at the counts to see them in words, such as "1 folder, 2 files selected".
- To clear the selection, choose Edit → Deselect All (or click empty space in the list).
- The right end of the status bar shows the drive of the active window's folder: its total size, free space and how much of it is used, with a bar that turns red at 90% as in File Explorer. Point at it for the exact numbers of bytes. It is updated every few seconds.
- View → Language - 言語 chooses the language: Same as Windows, 日本語 (Japanese) or English. The change takes effect when TuckIn starts again.

### Settings

Window positions, the open folders, saved layouts, the main window's default position, Always on Top, the search history, favorite folders, the network computers in the tree, hidden items, the language and the update check are saved in `settings.json` in the settings folder (see "Settings" in the table above). Delete that folder to start fresh. Help → About TuckIn also shows where the settings folder is.

Command line: `TuckIn.exe [--data-dir <folder>] [folder ...]`. Folders given on the command line are opened instead of the saved windows. `--data-dir` keeps the settings in another folder.

### Building it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet build src/TuckIn/TuckIn.csproj
```

`powershell -ExecutionPolicy Bypass -File tools\Build-Release.ps1` builds the release files (the installer and the portable version) in `dist`. The installer needs [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`). `tools\Build-Msix.ps1` builds the Microsoft Store package (it needs the Windows SDK).

The icon is drawn by `tools/IconGen`. After changing the artwork there, run `dotnet run --project tools/IconGen -- assets` to write `assets/TuckIn.svg`, `assets/TuckIn.ico` and the images for the MSIX package again.

### Privacy

TuckIn does not collect any data. The GitHub versions connect to the internet only for the update check above and to download an update you chose. The Microsoft Store version does not connect to the internet. See the [privacy policy](PRIVACY.md) for details.

### How it is made

TuckIn is written in C# with Windows Forms on .NET 10. This program was created with the help of Claude Code.

### License

TuckIn is released under the MIT License. See [LICENSE](LICENSE) for the full text.

Copyright (c) 2026 Nobuyoshi NIHONGI

The executables on the Releases page also contain the .NET runtime and Windows Forms, which are released by the .NET Foundation under the MIT License ([.NET runtime](https://github.com/dotnet/runtime/blob/main/LICENSE.TXT), [Windows Forms](https://github.com/dotnet/winforms/blob/main/LICENSE.TXT); their third-party notices are in the same repositories). The installer is made with [Inno Setup](https://jrsoftware.org/isinfo.php).
