using System.Media;
using System.Reflection;
using System.Runtime.InteropServices;

namespace TuckIn;

/// <summary>The MDI frame: menus, status bar, window arrangement and the saved session.</summary>
internal sealed partial class MainForm : Form
{
    private readonly string _dataDir;
    private readonly AppSettings _settings;
    private readonly IReadOnlyList<string> _startupFolders;
    private readonly IReadOnlyList<string> _restartArgs;      // to start TuckIn again the same way (--data-dir)
    private readonly CountStatusLabel _countLabel = new(); // the active window's folders and files (selected, or all)
    private readonly ToolStripStatusLabel _statusLabel;   // the rest of the active window's status (total size, sort order)
    private readonly ToolStripStatusLabel _messageLabel;  // result of the last command (copy, paste …)
    private readonly List<ToolStripMenuItem> _columnItems = new();
    private readonly List<(ToolStripMenuItem Item, BannerMode Mode)> _bannerItems = new();
    private readonly ToolStripMenuItem _favoritesMenu = new(T("よく使うフォルダ(&B)", "F&avorites"));
    private IFileWindow? _statusSource;

    public MainForm(string dataDir, AppSettings settings, IReadOnlyList<string> startupFolders, IReadOnlyList<string> restartArgs)
    {
        _dataDir = dataDir;
        _startupFolders = startupFolders;
        _restartArgs = restartArgs;
        _settings = settings;
        _settings.ListColumns = Math.Clamp(_settings.ListColumns, 1, 4);
        if (!Enum.IsDefined(_settings.OperationBanners)) _settings.OperationBanners = BannerMode.Always;
        Visibility.Current = new Visibility(_settings.ShowHidden, _settings.ShowProtected);

        Text = "TuckIn";
        IsMdiContainer = true;
        using (var iconStream = typeof(MainForm).Assembly.GetManifestResourceStream("TuckIn.ico"))
        {
            if (iconStream != null) Icon = new Icon(iconStream);
        }

        var statusStrip = new StatusStrip();
        _statusLabel = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        _messageLabel = new ToolStripStatusLabel { TextAlign = ContentAlignment.MiddleRight };
        statusStrip.Items.Add(_countLabel);
        statusStrip.Items.Add(_statusLabel);
        statusStrip.Items.Add(_messageLabel);
        AddUpdateStatusItems(statusStrip);
        AddDriveStatusItems(statusStrip);
        var menu = BuildMenu();
        MainMenuStrip = menu;
        Controls.Add(statusStrip);
        Controls.Add(menu);

        MdiChildActivate += (_, _) => OnActiveChildChanged();
        ApplyMainBounds();
        TopMost = _settings.AlwaysOnTop;
        UpdateShowHook();
        FormClosed += (_, _) => UpdateShowHook(closing: true);
    }

    public int ListColumns => _settings.ListColumns;

    /// <summary>表示 → 進み具合の帯.</summary>
    public BannerMode OperationBanners => _settings.OperationBanners;

    /// <summary>The order new folder windows start with.</summary>
    public SortOrder DefaultSort => new(_settings.SortKey, _settings.SortDescending);

    /// <summary>Makes the order just chosen in a window the one new windows start with.</summary>
    public void RememberSort(SortOrder order)
    {
        _settings.SortKey = order.Key;
        _settings.SortDescending = order.Descending;
    }

    private MdiClient? MdiClientArea => Controls.OfType<MdiClient>().FirstOrDefault();

    // ---- menus -------------------------------------------------------------------------

    private static ToolStripMenuItem Item(string text, Keys keys, EventHandler onClick)
    {
        var item = new ToolStripMenuItem(text, null, onClick);
        if (keys != Keys.None) item.ShortcutKeys = keys;
        return item;
    }

    private MenuStrip BuildMenu()
    {
        var cmd = Item(Terminal.MenuText(TerminalKind.CommandPrompt, 'P'), Keys.None, (_, _) => OpenTerminal(TerminalKind.CommandPrompt));
        var powerShell = Item(Terminal.MenuText(TerminalKind.PowerShell, 'S'), Keys.None, (_, _) => OpenTerminal(TerminalKind.PowerShell));
        var file = new ToolStripMenuItem(T("ファイル(&F)", "&File"));
        file.DropDownItems.AddRange(new ToolStripItem[]
        {
            Item(T("新しいウィンドウ(&N)", "&New Window"), Keys.Control | Keys.N, (_, _) => OpenExplorer(CurrentFolder())),
            Item(T("閉じる(&C)", "&Close"), Keys.Control | Keys.W, (_, _) => ActiveMdiChild?.Close()),
            new ToolStripSeparator(),
            Item(T("新しいフォルダを作成(&F)", "New &Folder"), Keys.Control | Keys.Shift | Keys.N, (_, _) => (ActiveMdiChild as ExplorerChildForm)?.CreateNewFolder()),
            Item(T("名前の変更(&M)", "Rena&me"), Keys.F2, (_, _) => (ActiveMdiChild as ExplorerChildForm)?.BeginRename()),
            Item(T("削除(&D)", "&Delete"), Keys.Delete, (_, _) => DeleteInActiveWindow(permanent: false)),
            Item(T("完全に削除(&E)", "Delete P&ermanently"), Keys.Shift | Keys.Delete, (_, _) => DeleteInActiveWindow(permanent: true)),
            new ToolStripSeparator(),
            cmd,
            powerShell,
            new ToolStripSeparator(),
            Item(T("ネットワークのコンピューターを追加(&K)...", "Add a Networ&k Computer..."), Keys.None, (_, _) => AddNetworkComputer()),
            Item(T("ごみ箱の整理(&R)...", "Organize the &Recycle Bin..."), Keys.None, (_, _) => OrganizeRecycleBin()),
            new ToolStripSeparator(),
            Item(T("終了(&X)", "E&xit"), Keys.None, (_, _) => Close()),
        });
        file.DropDownOpening += (_, _) => cmd.Enabled = powerShell.Enabled = TerminalFolder() != null;

        var edit = new ToolStripMenuItem(T("編集(&E)", "&Edit"));
        edit.DropDownItems.AddRange(new ToolStripItem[]
        {
            Item(T("切り取り(&T)", "Cu&t"), Keys.Control | Keys.X, (_, _) => CopyFilesToClipboard(cut: true)),
            Item(T("コピー(&C)", "&Copy"), Keys.Control | Keys.C, (_, _) => CopyFilesToClipboard(cut: false)),
            Item(T("貼り付け(&P)", "&Paste"), Keys.Control | Keys.V, (_, _) => Paste(null)),
            new ToolStripSeparator(),
            Item(T("フルパスをコピー(&F)", "Copy &Full Paths"), Keys.Control | Keys.Shift | Keys.C, (_, _) => CopyPaths(fullPath: true)),
            Item(T("ファイル名をコピー(&N)", "Copy File &Names"), Keys.Control | Keys.Alt | Keys.C, (_, _) => CopyPaths(fullPath: false)),
            new ToolStripSeparator(),
            Item(T("すべて選択(&A)", "Select &All"), Keys.Control | Keys.A, (_, _) => (ActiveMdiChild as IFileWindow)?.SelectAll()),
            Item(T("選択の解除(&D)", "&Deselect All"), Keys.None, (_, _) => (ActiveMdiChild as IFileWindow)?.SelectNone()),
        });

        var columns = new ToolStripMenuItem(T("列数(&L)", "Co&lumns"));
        for (int n = 1; n <= 4; n++)
        {
            int value = n;
            var item = new ToolStripMenuItem(T($"{n} 列(&{n})", n == 1 ? "&1 Column" : $"&{n} Columns"), null, (_, _) => SetListColumns(value))
            {
                Checked = n == _settings.ListColumns,
            };
            _columnItems.Add(item);
            columns.DropDownItems.Add(item);
        }
        var banners = new ToolStripMenuItem(T("進み具合の帯(&B)", "Progress &Banners"));
        foreach (var (mode, label) in new[]
        {
            (BannerMode.Never, T("出さない(&N)", "&Never")),
            (BannerMode.LongOnly, T("長くかかるときだけ(&L)", "Only for &Long Operations")),
            (BannerMode.Always, T("いつも出す(&A)", "&Always")),
        })
        {
            var item = new ToolStripMenuItem(label, null, (_, _) => SetBannerMode(mode)) { Checked = mode == _settings.OperationBanners };
            _bannerItems.Add((item, mode));
            banners.DropDownItems.Add(item);
        }
        var sort = new ToolStripMenuItem(T("並べ替え(&O)", "S&ort By"));
        sort.DropDownItems.AddRange(ExplorerChildForm.CreateSortMenuItems(() => ActiveMdiChild as ExplorerChildForm, RememberSort));
        sort.DropDownOpening += (_, _) => ExplorerChildForm.UpdateSortMenuItems(sort.DropDownItems, ActiveMdiChild as ExplorerChildForm);
        var view = new ToolStripMenuItem(T("表示(&V)", "&View"));
        var (showHidden, showProtected) = CreateVisibilityMenuItems();
        showHidden.ShortcutKeys = Keys.Control | Keys.H;
        var alwaysOnTop = CreateAlwaysOnTopItem();
        view.DropDownOpening += (_, _) =>
        {
            UpdateVisibilityMenuItems(showHidden, showProtected);
            alwaysOnTop.Checked = TopMost;
        };
        // Ctrl+\ (the ¥ key on Japanese keyboards; WinForms would show the key as "Oem5").
        var toRoot = Item(T("ドライブの一番上へ(&D)", "Top of the &Drive"), Keys.Control | Keys.Oem5, (_, _) => (ActiveMdiChild as ExplorerChildForm)?.GoToRoot());
        toRoot.ShortcutKeyDisplayString = @"Ctrl+\";
        view.DropDownItems.AddRange(new ToolStripItem[]
        {
            Item(T("上のフォルダへ(&U)", "&Up One Level"), Keys.Alt | Keys.Up, (_, _) => (ActiveMdiChild as ExplorerChildForm)?.GoUp()),
            toRoot,
            Item(T("最新の情報に更新(&R)", "&Refresh"), Keys.F5, (_, _) => (ActiveMdiChild as IFileWindow)?.RefreshContents()),
            Item(T("ツリーをすべて折りたたむ(&T)", "Collapse the &Tree"), Keys.None, (_, _) => (ActiveMdiChild as ExplorerChildForm)?.CollapseTree()),
            new ToolStripSeparator(),
            sort,
            columns,
            banners,
            new ToolStripSeparator(),
            showHidden,
            showProtected,
            new ToolStripSeparator(),
            alwaysOnTop,
            CreateLanguageMenu(),
        });

        var search = new ToolStripMenuItem(T("検索(&S)", "&Search"));
        search.DropDownItems.Add(Item(T("ファイル名で検索(&F)...", "Search by File &Name..."), Keys.Control | Keys.F, (_, _) => OpenSearch(null)));

        var window = new ToolStripMenuItem(T("ウィンドウ(&W)", "&Window"));
        var toDefault = Item(T("メインウィンドウを既定の位置に戻す(&R)", "&Restore Main Window to Default Position"), Keys.None, (_, _) => MoveToDefaultMainPosition());
        window.DropDownItems.AddRange(new ToolStripItem[]
        {
            Item(T("重ねて表示(&C)", "&Cascade"), Keys.None, (_, _) => Arrange(MdiLayout.Cascade)),
            Item(T("上下に並べる(&H)", "Tile &Horizontally"), Keys.None, (_, _) => Arrange(MdiLayout.TileHorizontal)),
            Item(T("左右に並べる(&V)", "Tile &Vertically"), Keys.None, (_, _) => Arrange(MdiLayout.TileVertical)),
            Item(T("格子状に並べる(&G)", "Tile in a &Grid"), Keys.None, (_, _) => ArrangeGrid()),
            // Packs the minimized windows along the bottom of the main window.
            Item(T("最小化したウィンドウを整列(&A)", "&Arrange Minimized Windows"), Keys.None, (_, _) => LayoutMdi(MdiLayout.ArrangeIcons)),
            new ToolStripSeparator(),
            CreateLayoutMenu(),
            new ToolStripSeparator(),
            Item(T("メインウィンドウの位置を既定にする(&D)", "Set Main Window Position as &Default"), Keys.None, (_, _) => SetDefaultMainPosition()),
            toDefault,
        });
        window.DropDownOpening += (_, _) => toDefault.Enabled = DefaultMainBounds != null;
        // TuckIn's own list of windows: WinForms' MdiWindowListItem rebuilds its list only when the active
        // window changes, so a window that went to another folder kept its old title there.
        int fixedItems = window.DropDownItems.Count;
        window.DropDownOpening += (_, _) => RebuildWindowList(window, fixedItems);

        var help = new ToolStripMenuItem(T("ヘルプ(&H)", "&Help"));
        help.DropDownItems.AddRange(CreateUpdateMenuItems());
        help.DropDownItems.Add(Item(T("バージョン情報(&A)", "&About TuckIn"), Keys.None, (_, _) => ShowAbout()));

        var menu = new MenuStrip();
        RebuildFavoritesMenu();
        menu.Items.AddRange(new ToolStripItem[] { file, edit, view, _favoritesMenu, search, window, help });
        return menu;
    }

    /// <summary>Lists the open windows below the arrange commands, with their titles as they are now.</summary>
    private void RebuildWindowList(ToolStripMenuItem window, int fixedItems)
    {
        while (window.DropDownItems.Count > fixedItems)
        {
            var old = window.DropDownItems[fixedItems];
            window.DropDownItems.RemoveAt(fixedItems);
            old.Dispose();
        }
        var children = MdiChildren;
        if (children.Length == 0) return;
        window.DropDownItems.Add(new ToolStripSeparator());
        for (int i = 0; i < children.Length; i++)
        {
            var child = children[i];
            string title = child.Text.Replace("&", "&&");
            string number = i < 9 ? $"&{i + 1}" : $"{i + 1}";
            window.DropDownItems.Add(new ToolStripMenuItem($"{number} {title}", null, (_, _) => ActivateChild(child))
            {
                Checked = child == ActiveMdiChild,
            });
        }
    }

    private static void ActivateChild(Form child)
    {
        if (child.IsDisposed) return;
        if (child.WindowState == FormWindowState.Minimized) child.WindowState = FormWindowState.Normal;
        child.Activate();
    }

    private void SetListColumns(int n)
    {
        _settings.ListColumns = n;
        for (int i = 0; i < _columnItems.Count; i++) _columnItems[i].Checked = i + 1 == n;
        foreach (var child in MdiChildren.OfType<ExplorerChildForm>()) child.ListColumns = n;
    }

    /// <summary>
    /// 表示 → 進み具合の帯: never, only once Windows shows its own progress window (or a question), or always.
    /// The window title and the taskbar show the progress in every case.
    /// </summary>
    private void SetBannerMode(BannerMode mode)
    {
        _settings.OperationBanners = mode;
        foreach (var (item, itemMode) in _bannerItems) item.Checked = itemMode == mode;
        SaveSettings();
        foreach (var child in MdiChildren.OfType<ExplorerChildForm>()) child.ApplyBannerMode();
    }

    // ---- hidden items ------------------------------------------------------------------------

    /// <summary>The two check items for hidden items; shared by the 表示 menu and the list's menu.</summary>
    public (ToolStripMenuItem ShowHidden, ToolStripMenuItem ShowProtected) CreateVisibilityMenuItems()
    {
        var hidden = new ToolStripMenuItem(T("隠しファイルを表示(&H)", "Show &Hidden Items"), null,
            (_, _) => SetVisibility(Visibility.Current with { ShowHidden = !Visibility.Current.ShowHidden }));
        var protectedItems = new ToolStripMenuItem(T("保護されたシステムファイルを表示(&S)", "Show Protected &System Files"), null,
            (_, _) => SetVisibility(Visibility.Current with { ShowProtected = !Visibility.Current.ShowProtected }));
        UpdateVisibilityMenuItems(hidden, protectedItems);
        return (hidden, protectedItems);
    }

    public static void UpdateVisibilityMenuItems(ToolStripMenuItem hidden, ToolStripMenuItem protectedItems)
    {
        hidden.Checked = Visibility.Current.ShowHidden;
        // Protected items are hidden items too, so they can be shown only while hidden items are.
        protectedItems.Checked = Visibility.Current.ShowHidden && Visibility.Current.ShowProtected;
        protectedItems.Enabled = Visibility.Current.ShowHidden;
    }

    private void SetVisibility(Visibility value)
    {
        Visibility.Current = value;
        _settings.ShowHidden = value.ShowHidden;
        _settings.ShowProtected = value.ShowProtected;
        SaveSettings();
        foreach (var child in MdiChildren.OfType<ExplorerChildForm>()) child.ApplyVisibility();
        _messageLabel.Text = !value.ShowHidden ? T("隠しファイルを表示しません", "Hidden items are not shown")
            : value.ShowProtected ? T("隠しファイルと保護されたシステムファイルを表示します", "Hidden items and protected system files are shown")
            : T("隠しファイルを表示します", "Hidden items are shown");
    }

    private void ShowAbout()
    {
        string version = UpdateCheck.CurrentVersion;
        const string Copyright = "Copyright (c) 2026 Nobuyoshi NIHONGI";
        // A task dialog rather than a message box, so the project page can be a link.
        string link = $"<a href=\"{UpdateCheck.RepoUrl}\">{UpdateCheck.RepoUrl}</a>";
        var page = new TaskDialogPage
        {
            Caption = T("バージョン情報", "About TuckIn"),
            Icon = TaskDialogIcon.Information,
            EnableLinks = true,
            Text = T($"TuckIn {version}（{Distribution.Label}）\n{Copyright}\n\n{link}\n\n設定の保存先: {_dataDir}",
                     $"TuckIn {version} ({Distribution.Label})\n{Copyright}\n\n{link}\n\nSettings folder: {_dataDir}"),
            Buttons = { TaskDialogButton.OK },
        };
        page.LinkClicked += (_, _) => Shell.OpenUrl(UpdateCheck.RepoUrl); // only TuckIn's own page, whatever the link says
        TaskDialog.ShowDialog(this, page);
    }

    // ---- language --------------------------------------------------------------------------

    /// <summary>表示 → 言語: the language of Windows, Japanese or English, used from the next start.</summary>
    private ToolStripMenuItem CreateLanguageMenu()
    {
        // Named in both languages, so it can be found whichever one is showing.
        var menu = new ToolStripMenuItem(T("言語 - Language(&G)", "Lan&guage - 言語"));
        (string Value, string Text)[] choices =
        {
            (Lang.Auto, T("Windows に合わせる(&W)", "Same as &Windows")),
            (Lang.Japanese, "日本語 (&Japanese)"),
            (Lang.English, "&English"),
        };
        foreach (var (value, text) in choices)
        {
            var item = new ToolStripMenuItem(text) { Tag = value };
            item.Click += (_, _) => SetLanguage(value);
            menu.DropDownItems.Add(item);
        }
        menu.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripMenuItem item in menu.DropDownItems) item.Checked = (string)item.Tag! == CurrentLanguageSetting;
        };
        return menu;
    }

    private string CurrentLanguageSetting => _settings.Language is Lang.Japanese or Lang.English ? _settings.Language : Lang.Auto;

    private void SetLanguage(string value)
    {
        if (value == CurrentLanguageSetting) return;
        _settings.Language = value;
        SaveSettings();
        bool japanese = value switch
        {
            Lang.Japanese => true,
            Lang.English => false,
            _ => Lang.WindowsIsJapanese,
        };
        if (japanese == IsJapanese) return; // e.g. "same as Windows" on Japanese Windows while Japanese is showing

        // Said in the language chosen, which is the one the user reads.
        string Say(string ja, string en) => japanese ? ja : en;
        var restart = new TaskDialogButton(Say("いま起動し直す", "Restart Now"));
        var later = new TaskDialogButton(Say("後で", "Later"));
        var dialog = new TaskDialogPage
        {
            Caption = "TuckIn",
            Heading = Say("言語は、TuckIn を起動し直すと切り替わります", "The language changes when TuckIn starts again"),
            Text = Say("開いているウィンドウは、起動し直したあとも元に戻ります。", "The windows that are open now will be open again."),
            Icon = TaskDialogIcon.Information,
            AllowCancel = true,
            Buttons = { restart, later },
            DefaultButton = restart,
        };
        if (TaskDialog.ShowDialog(this, dialog) != restart) return;
        if (_operations.Any(o => o.IsActive))
        {
            MessageBox.Show(this, T("コピー・移動・削除が終わってから、起動し直してください。", "Restart TuckIn after the copy, move or delete has finished."),
                "TuckIn", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        Restart();
    }

    // ---- child windows ---------------------------------------------------------------------

    private string CurrentFolder() => (ActiveMdiChild as ExplorerChildForm)?.CurrentPath ?? FolderTreeView.HomePath;

    /// <summary>The folder a terminal opens in: the one shown, or for search results the selected item's folder.</summary>
    private string? TerminalFolder() => ActiveMdiChild switch
    {
        ExplorerChildForm child when Network.IsServerPath(child.CurrentPath) => null, // a computer, not a folder
        ExplorerChildForm child => child.CurrentPath,
        SearchResultForm results => results.TerminalFolder,
        _ => null,
    };

    private void OpenTerminal(TerminalKind kind)
    {
        if (TerminalFolder() is { } folder) Terminal.Open(kind, folder, this);
    }

    public void ShowMessage(string text) => _messageLabel.Text = text;

    // ---- network computers ---------------------------------------------------------------------

    /// <summary>The computers shown in the folder tree after the drives (\\NAME).</summary>
    public IReadOnlyList<string> NetworkComputers => _settings.NetworkComputers;

    /// <summary>Asks for a computer's name, adds it to the tree of every window, and shows its shares.</summary>
    private void AddNetworkComputer()
    {
        using var dlg = new NetworkComputerDialog();
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Computer is not { } server) return;
        if (!_settings.NetworkComputers.Any(c => string.Equals(c, server, StringComparison.OrdinalIgnoreCase)))
        {
            _settings.NetworkComputers.Add(server);
            SaveSettings();
            foreach (var child in MdiChildren.OfType<ExplorerChildForm>()) child.UpdateComputers(_settings.NetworkComputers);
            _messageLabel.Text = T($"{server} をツリーに追加しました", $"Added {server} to the tree");
        }
        if (ActiveMdiChild is ExplorerChildForm explorer)
        {
            explorer.Navigate(server);
            explorer.FocusList();
        }
        else
        {
            OpenExplorer(server);
        }
    }

    public void RemoveNetworkComputer(string server)
    {
        int removed = _settings.NetworkComputers.RemoveAll(c => string.Equals(c, server, StringComparison.OrdinalIgnoreCase));
        if (removed == 0) return;
        SaveSettings();
        foreach (var child in MdiChildren.OfType<ExplorerChildForm>()) child.UpdateComputers(_settings.NetworkComputers);
        _messageLabel.Text = T($"{server} をツリーから外しました", $"Removed {server} from the tree");
    }

    // ---- よく使うフォルダ ---------------------------------------------------------------------

    /// <summary>
    /// Rebuilds the menu whenever the list changes, so Ctrl+1 … Ctrl+9 work without opening it.
    /// </summary>
    private void RebuildFavoritesMenu()
    {
        foreach (ToolStripItem old in _favoritesMenu.DropDownItems) old.Image?.Dispose();
        _favoritesMenu.DropDownItems.Clear();
        _favoritesMenu.DropDown.ShowItemToolTips = true;

        _favoritesMenu.DropDownItems.Add(Item(T("このフォルダを登録(&A)", "&Add This Folder"), Keys.Control | Keys.D, (_, _) =>
            AddFavorite((ActiveMdiChild as ExplorerChildForm)?.CurrentPath)));
        _favoritesMenu.DropDownItems.Add(Item(T("整理(&O)...", "&Organize..."), Keys.None, (_, _) => OrganizeFavorites()));

        // Each folder shows as its name, or as its full path when it has none. A path wider than a third of
        // the screen loses folders in the middle (C:\Users\...\Docs). The tooltip has the whole path
        // whenever the menu does not.
        var favorites = _settings.Favorites;
        if (favorites.Count > 0) _favoritesMenu.DropDownItems.Add(new ToolStripSeparator());
        var font = _favoritesMenu.DropDown.Font;
        int maxWidth = Screen.FromControl(this).WorkingArea.Width / 3;
        for (int i = 0; i < favorites.Count; i++)
        {
            var favorite = favorites[i];
            string shown = favorite.Name.Length > 0 ? favorite.Name
                : PathUtil.Compact(favorite.Path, s => TextRenderer.MeasureText(s, font).Width, maxWidth);
            string text = shown.Replace("&", "&&");
            var item = new ToolStripMenuItem(i < 9 ? $"&{i + 1}  {text}" : $"    {text}")
            {
                ToolTipText = shown == favorite.Path ? null : favorite.Path,
                Image = IconCache.Shared.Get(favorite.Path, isDirectory: true)?.ToBitmap(),
            };
            if (i < 9) item.ShortcutKeys = Keys.Control | (Keys.D1 + i);
            item.Click += (_, _) => GoToFavorite(favorite);
            _favoritesMenu.DropDownItems.Add(item);
        }
    }

    /// <summary>Registers <paramref name="path"/>, unless it is already there.</summary>
    public void AddFavorite(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            SystemSounds.Beep.Play();
            return;
        }
        if (_settings.Favorites.FirstOrDefault(f => PathUtil.SamePath(f.Path, path)) is { } existing)
        {
            _messageLabel.Text = T($"「{existing.Label}」はもう登録されています", $"\"{existing.Label}\" is already in Favorites");
            return;
        }
        var favorite = new FavoriteFolder { Path = path };
        _settings.Favorites.Add(favorite);
        SaveSettings();
        RebuildFavoritesMenu();
        _messageLabel.Text = T($"「{favorite.Label}」をよく使うフォルダに登録しました", $"Added \"{favorite.Label}\" to Favorites");
    }

    /// <summary>
    /// Shows the folder in the active window (Shift: in a new window). A folder that has gone
    /// missing can be taken off the list right away.
    /// </summary>
    private void GoToFavorite(FavoriteFolder favorite)
    {
        bool newWindow = (ModifierKeys & Keys.Shift) != 0;
        // A computer is not a folder; whether it answers shows when its shares are listed.
        if (!Network.IsServerPath(favorite.Path) && !Directory.Exists(favorite.Path))
        {
            var answer = MessageBox.Show(this,
                T($"フォルダが見つかりません。\n{favorite.Path}\n\n{(favorite.Name.Length > 0 ? $"「{favorite.Name}」" : "このフォルダ")}をよく使うフォルダから外しますか?",
                  $"The folder was not found.\n{favorite.Path}\n\nRemove {(favorite.Name.Length > 0 ? $"\"{favorite.Name}\"" : "it")} from Favorites?"),
                "TuckIn", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer == DialogResult.Yes)
            {
                _settings.Favorites.Remove(favorite);
                SaveSettings();
                RebuildFavoritesMenu();
            }
            return;
        }

        if (!newWindow && ActiveMdiChild is ExplorerChildForm explorer)
        {
            explorer.Navigate(favorite.Path);
            explorer.FocusList();
        }
        else
        {
            OpenExplorer(favorite.Path);
        }
    }

    private void OrganizeFavorites()
    {
        using var dlg = new FavoritesDialog(_settings.Favorites, (ActiveMdiChild as ExplorerChildForm)?.CurrentPath);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _settings.Favorites = dlg.Result;
        SaveSettings();
        RebuildFavoritesMenu();
    }

    public ExplorerChildForm OpenExplorer(string path, string? focusName = null)
    {
        var child = new ExplorerChildForm(this, path, focusName) { MdiParent = this };
        SizeNewChild(child);
        child.Show();
        return child;
    }

    /// <summary>New windows take three quarters of the frame; Windows still picks the cascaded position.</summary>
    private void SizeNewChild(Form child)
    {
        if (MdiClientArea is not { } client) return;
        var area = client.ClientSize;
        child.Size = new Size(Math.Max(LogicalToDeviceUnits(400), area.Width * 3 / 4),
            Math.Max(LogicalToDeviceUnits(300), area.Height * 3 / 4));
    }

    public void OpenSearch(string? origin)
    {
        origin ??= (ActiveMdiChild as IFileWindow)?.SearchOrigin ?? FolderTreeView.HomePath;
        using var dlg = new SearchDialog(origin, _settings.SearchOrigins, _settings.SearchPatterns, _settings.SearchIncludeSubfolders);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        AppSettings.PushHistory(_settings.SearchOrigins, dlg.Origin);
        AppSettings.PushHistory(_settings.SearchPatterns, dlg.Pattern);
        _settings.SearchIncludeSubfolders = dlg.IncludeSubfolders;
        SaveSettings();

        var result = new SearchResultForm(this, dlg.Origin, dlg.Pattern, dlg.IncludeSubfolders) { MdiParent = this };
        SizeNewChild(result);
        result.Show();
    }

    private void Arrange(MdiLayout layout)
    {
        RestoreMaximized();
        LayoutMdi(layout);
    }

    private void RestoreMaximized()
    {
        foreach (var child in MdiChildren)
            if (child.WindowState == FormWindowState.Maximized) child.WindowState = FormWindowState.Normal;
    }

    /// <summary>Tiles the open windows in a grid: 4 → 2×2, 5 → 3 + 2, 9 → 3×3 …</summary>
    private void ArrangeGrid(bool again = true)
    {
        RestoreMaximized();
        var kids = MdiChildren.Where(f => f.Visible && f.WindowState != FormWindowState.Minimized).ToArray();
        if (kids.Length == 0 || MdiClientArea is not { } client) return;
        var area = client.ClientRectangle;
        int cols = (int)Math.Ceiling(Math.Sqrt(kids.Length));
        int rows = (kids.Length + cols - 1) / cols;
        int rowHeight = area.Height / rows;
        for (int i = 0; i < kids.Length; i++)
        {
            int r = i / cols;
            int inRow = r == rows - 1 ? kids.Length - cols * (rows - 1) : cols;
            int c = i % cols;
            int width = area.Width / inRow;
            kids[i].Bounds = new Rectangle(area.X + c * width, area.Y + r * rowHeight, width, rowHeight);
        }
        // Windows that stuck out gave the area scrollbars, which go away a moment after the windows
        // fit; the area is bigger then, so place the windows once more to fill it.
        if (!again) return;
        BeginInvoke(() =>
        {
            if (!client.IsDisposed && client.ClientRectangle != area) ArrangeGrid(again: false);
        });
    }

    // ---- copy and move ----------------------------------------------------------------------

    /// <summary>Puts the selected files on the clipboard for pasting here or in Explorer.</summary>
    public void CopyFilesToClipboard(bool cut)
    {
        if (ActiveMdiChild is not IFileWindow window) return;
        var paths = window.GetTargetPaths();
        if (paths.Count == 0)
        {
            SystemSounds.Beep.Play();
            return;
        }
        SetClipboardFiles(paths, cut);
    }

    /// <summary>True (with a beep) when <paramref name="paths"/> has a network computer or a whole share, which cannot be cut, renamed or deleted.</summary>
    private static bool RefuseNetworkRoots(IEnumerable<string> paths)
    {
        if (!paths.Any(p => Network.IsServerPath(p) || Network.IsShareRoot(p))) return false;
        SystemSounds.Beep.Play();
        return true;
    }

    public void SetClipboardFiles(IReadOnlyList<string> paths, bool cut)
    {
        if (cut && RefuseNetworkRoots(paths)) return;
        _messageLabel.Text = FileClipboard.Set(paths, cut)
            ? T($"{paths.Count} 個の項目を{(cut ? "切り取りました" : "コピーしました")}。貼り付け先で Ctrl+V を押してください",
                $"{(cut ? "Cut" : "Copied")} {Fmt.Items(paths.Count)}. Press Ctrl+V where you want to paste them")
            : T("クリップボードにコピーできませんでした（ほかのアプリが使用中です）", "Could not copy to the clipboard (another app is using it)");
    }

    /// <summary>Pastes files from the clipboard into <paramref name="destination"/>, or the active window's folder.</summary>
    public void Paste(string? destination)
    {
        destination ??= (ActiveMdiChild as ExplorerChildForm)?.CurrentPath;
        if (destination == null || Network.IsServerPath(destination))
        {
            SystemSounds.Beep.Play();
            return;
        }
        // Pasting does not wait: the operation reports its own result.
        if (FileClipboard.Get() is { } clip)
            _ = RunFileOperation(clip.Cut ? FileOpKind.Move : FileOpKind.Copy, clip.Paths, destination, clearClipboardAfter: clip.Cut);
        // Items without paths (copied inside a zip folder) are copied out, even when they were cut.
        else if (FileClipboard.GetItems() is { } items)
            _ = CopyShellItems(items, destination);
        else
            SystemSounds.Beep.Play();
    }

    /// <summary>Carries out a drop on a list or a tree.</summary>
    public void RunDrop(FilesDroppedEventArgs e)
    {
        // The drop waits for the operation before it returns to another app (see DropCompletion).
        if (e.Data.Paths is { } paths) e.Operation = RunFileOperation(e.Kind, paths, e.TargetFolder);
        else if (e.Data.Items is { } items) e.Operation = CopyShellItems(items, e.TargetFolder);
    }

    /// <summary>Copies items that have no file path (such as files inside a zip folder) into <paramref name="destination"/>.</summary>
    private async Task CopyShellItems(ShellItemList items, string destination)
    {
        _messageLabel.Text = T($"{items.Count} 個の項目をコピーしています…", $"Copying {Fmt.Items(items.Count)}…");
        var before = ListNames(destination);
        var operation = StartTracking(new RunningOperation(OperationKind.Copy, items.Count, new[] { destination }, destination));
        bool completed;
        try
        {
            completed = await FileOperations.CopyShellItemsAsync(items, destination, Handle, operation);
        }
        catch (Exception ex)
        {
            FinishTracking(operation, OperationState.Failed);
            string failed = T("コピーできませんでした", "Could not copy");
            _messageLabel.Text = failed;
            MessageBox.Show(this, $"{failed}{T("。", ".")}\n\n{ex.Message}", "TuckIn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (IsDisposed) return;
        FinishTracking(operation, completed ? OperationState.Completed : OperationState.Cancelled);

        var added = ListNames(destination).Where(n => !before.Contains(n)).ToList();
        NotifyChanged(new[] { destination }, destination, added.Count > 0 ? added : items.Names);

        _messageLabel.Text = completed
            ? T($"{items.Count} 個の項目をコピーしました", $"Copied {Fmt.Items(items.Count)}")
            : T("コピーを中止しました（一部だけ済んでいる場合があります）", "Copy stopped (some items may be done)");
    }

    /// <summary>
    /// Copies or moves through Windows' copy engine, then refreshes the windows showing the
    /// destination and selects what arrived there.
    /// </summary>
    public async Task RunFileOperation(FileOpKind kind, IReadOnlyList<string> sources, string destination, bool clearClipboardAfter = false)
    {
        // Moving an item into the folder it is already in does nothing.
        var list = kind == FileOpKind.Move
            ? sources.Where(s => !PathUtil.SamePath(Path.GetDirectoryName(s), destination)).ToList()
            : sources.ToList();
        if (list.Count == 0) return;

        bool copy = kind == FileOpKind.Copy;
        string verb = copy ? "コピー" : "移動";
        _messageLabel.Text = T($"{list.Count} 個の項目を{verb}しています…", $"{(copy ? "Copying" : "Moving")} {Fmt.Items(list.Count)}…");
        var before = ListNames(destination);
        var sourceFolders = list.Select(s => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(s)) ?? "");
        var operation = StartTracking(new RunningOperation(
            kind == FileOpKind.Copy ? OperationKind.Copy : OperationKind.Move, list.Count, sourceFolders.Append(destination), destination));
        bool completed;
        try
        {
            completed = await FileOperations.RunAsync(kind, list, destination, Handle, operation);
        }
        catch (Exception ex)
        {
            FinishTracking(operation, OperationState.Failed);
            string failed = T($"{verb}できませんでした", copy ? "Could not copy" : "Could not move");
            _messageLabel.Text = failed;
            MessageBox.Show(this, $"{failed}{T("。", ".")}\n\n{ex.Message}", "TuckIn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (IsDisposed) return;
        FinishTracking(operation, completed ? OperationState.Completed : OperationState.Cancelled);

        if (completed && clearClipboardAfter) FileClipboard.Clear();

        // A window showing a moved folder (or something inside it) follows it to its new place,
        // instead of falling back to the folder it was in.
        if (kind == FileOpKind.Move)
        {
            foreach (var source in list)
            {
                string moved = Path.Combine(destination, Path.GetFileName(Path.TrimEndingDirectorySeparator(source)));
                if (!Directory.Exists(PathUtil.ForIo(source)) && Directory.Exists(PathUtil.ForIo(moved)))
                    foreach (var child in MdiChildren.OfType<ExplorerChildForm>()) child.NotifyRenamed(source, moved);
            }
        }

        // Select what arrived: new names (such as "a - コピー.txt"), or the original names when
        // existing files were replaced.
        var added = ListNames(destination).Where(n => !before.Contains(n)).ToList();
        var names = added.Count > 0
            ? added
            : list.Select(s => Path.GetFileName(Path.TrimEndingDirectorySeparator(s))).ToList();
        var folders = list.Select(s => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(s)) ?? "").Append(destination);
        NotifyChanged(folders, destination, names);

        // Set last: reloading a window updates the status bar with its selection.
        _messageLabel.Text = completed
            ? T($"{list.Count} 個の項目を{verb}しました", $"{(copy ? "Copied" : "Moved")} {Fmt.Items(list.Count)}")
            : T($"{verb}を中止しました（一部だけ済んでいる場合があります）", $"{(copy ? "Copy" : "Move")} stopped (some items may be done)");
    }

    // ---- operations in progress ----------------------------------------------------------------

    private readonly List<RunningOperation> _operations = new();
    private System.Windows.Forms.Timer? _operationTimer;

    /// <summary>Copies, moves and deletes that are running or finished a moment ago.</summary>
    public IReadOnlyList<RunningOperation> Operations => _operations;

    /// <summary>Raised when an operation starts, makes progress, stops, finishes or goes away.</summary>
    public event EventHandler? OperationsChanged;

    private RunningOperation StartTracking(RunningOperation operation)
    {
        _operations.Add(operation);
        operation.Changed += (_, _) => OnOperationsChanged();
        if (_operationTimer == null)
        {
            // Once a second: notice operations that wait for an answer in a Windows dialog.
            _operationTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _operationTimer.Tick += (_, _) =>
            {
                foreach (var op in _operations.ToList()) op.CheckWaiting();
                FlashIfWaitingInBackground();
            };
        }
        _operationTimer.Start();
        OnOperationsChanged();
        return operation;
    }

    /// <summary>Shows the result for a few seconds, then takes the operation off the windows.</summary>
    private async void FinishTracking(RunningOperation operation, OperationState state, int? doneCount = null)
    {
        operation.Finish(state, doneCount);
        UpdateDriveStatus(force: true); // the free space has changed; do not wait for the next refresh
        // Say so on the taskbar when TuckIn is in the background.
        if (ActiveForm == null && !IsDisposed) TaskbarProgress.Flash(Handle);
        await Task.Delay(6000);
        if (IsDisposed) return;
        _operations.Remove(operation);
        if (!_operations.Any(o => o.IsActive)) _operationTimer?.Stop();
        OnOperationsChanged();
    }

    private void OnOperationsChanged()
    {
        UpdateTaskbarProgress();
        OperationsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>One bar for everything running: the average progress, yellow while any is waiting.</summary>
    private void UpdateTaskbarProgress()
    {
        if (!IsHandleCreated) return;
        var active = _operations.Where(o => o.IsActive).ToList();
        if (active.Count == 0)
        {
            TaskbarProgress.Set(Handle, TaskbarProgress.State.None);
            return;
        }
        if (active.Any(o => o.State == OperationState.Waiting))
        {
            // A full yellow bar: a yellow bar at the real percentage can be too short to notice (0% while
            // Windows asks "置換またはスキップ" before anything is copied).
            TaskbarProgress.Set(Handle, TaskbarProgress.State.Paused, 100);
            return;
        }
        if (active.All(o => o.Percent < 0))
        {
            TaskbarProgress.Set(Handle, TaskbarProgress.State.Indeterminate);
            return;
        }
        TaskbarProgress.Set(Handle, TaskbarProgress.State.Normal, (int)active.Average(o => Math.Max(0, o.Percent)));
    }

    private bool _flashedForWaiting;

    /// <summary>Flashes the taskbar button once when an operation waits for an answer while TuckIn is in the background.</summary>
    private void FlashIfWaitingInBackground()
    {
        bool waiting = _operations.Any(o => o.State == OperationState.Waiting);
        if (!waiting)
        {
            _flashedForWaiting = false;
            return;
        }
        if (_flashedForWaiting || ActiveForm != null || IsDisposed) return;
        TaskbarProgress.Flash(Handle);
        _flashedForWaiting = true;
    }

    private void DeleteInActiveWindow(bool permanent)
    {
        switch (ActiveMdiChild)
        {
            case ExplorerChildForm explorer:
                explorer.DeleteSelected(permanent);
                break;
            case SearchResultForm search when search.GetTargetPaths() is { Count: > 0 } paths:
                RunDelete(paths, permanent);
                break;
        }
    }

    /// <summary>Deletes to the Recycle Bin (or permanently); Windows asks for confirmation as in Explorer.</summary>
    public async void RunDelete(IReadOnlyList<string> paths, bool permanent)
    {
        if (paths.Count == 0 || RefuseNetworkRoots(paths)) return;
        var folders = paths.Select(p => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(p)) ?? "").ToList();
        var operation = StartTracking(new RunningOperation(
            permanent ? OperationKind.Delete : OperationKind.Recycle, paths.Count, folders, null));
        try
        {
            await FileOperations.DeleteAsync(paths, permanent, Handle, operation);
        }
        catch (Exception ex)
        {
            FinishTracking(operation, OperationState.Failed);
            _messageLabel.Text = T("削除できませんでした", "Could not delete");
            MessageBox.Show(this, T($"削除できませんでした。\n\n{ex.Message}", $"Could not delete.\n\n{ex.Message}"), "TuckIn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (IsDisposed) return;

        int gone = paths.Count(p => !File.Exists(p) && !Directory.Exists(p));
        FinishTracking(operation, gone == paths.Count ? OperationState.Completed : OperationState.Cancelled, gone);
        NotifyChanged(folders);
        foreach (var search in MdiChildren.OfType<SearchResultForm>()) search.RemoveMissing();
        _messageLabel.Text = gone == 0 ? T("削除しませんでした", "Nothing was deleted")
            : permanent ? T($"{gone} 個の項目を完全に削除しました", $"Deleted {Fmt.Items(gone)} permanently")
            : T($"{gone} 個の項目をごみ箱に移動しました", $"Moved {Fmt.Items(gone)} to the Recycle Bin");
    }

    /// <summary>
    /// ファイル → ごみ箱の整理: the user picks a drive whose Recycle Bin is over its maximum size and confirms;
    /// exactly those oldest items are then deleted permanently by TuckIn (see <see cref="RecycleBinPurgeForm"/>).
    /// </summary>
    private void OrganizeRecycleBin()
    {
        IReadOnlyList<RecycledItem> items;
        string drive;
        using (var dlg = new RecycleBinDialog())
        {
            if (dlg.ShowDialog(this) != DialogResult.OK || dlg.ChosenBin is not { } bin || dlg.ChosenItems.Count == 0) return;
            items = dlg.ChosenItems;
            drive = bin.Drive;
        }
        using var purge = new RecycleBinPurgeForm(drive, items);
        purge.ShowDialog(this);
        _messageLabel.Text = purge.Stopped
            ? T($"{drive} のごみ箱の整理を中止しました（{Fmt.Items(purge.DeletedItems)}、{Fmt.ShortSize(purge.DeletedBytes)} を削除済み）",
                $"Stopped organizing the Recycle Bin on {drive} ({Fmt.Items(purge.DeletedItems)}, {Fmt.ShortSize(purge.DeletedBytes)} deleted)")
            : T($"{drive} のごみ箱から {Fmt.Items(purge.DeletedItems)}（{Fmt.ShortSize(purge.DeletedBytes)}）を完全に削除しました",
                $"Deleted {Fmt.Items(purge.DeletedItems)} ({Fmt.ShortSize(purge.DeletedBytes)}) permanently from the Recycle Bin on {drive}");
        if (purge.Failed.Count > 0)
            MessageBox.Show(this, T($"次の {Fmt.Items(purge.Failed.Count)}は削除できませんでした（ごみ箱に残っています）。\n\n", $"{Fmt.Items(purge.Failed.Count)} could not be deleted (they are still in the Recycle Bin).\n\n")
                + string.Join("\n", purge.Failed.Take(10)) + (purge.Failed.Count > 10 ? "\n…" : ""),
                "TuckIn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    /// <summary>Renames through Windows' copy engine, then follows the new name in every window.</summary>
    public async void RunRename(string path, string newName)
    {
        if (RefuseNetworkRoots(new[] { path })) return;
        string old = Path.TrimEndingDirectorySeparator(path);
        string parent = Path.GetDirectoryName(old) ?? "";
        string newPath = Path.Combine(parent, newName);
        bool completed;
        try
        {
            if (FileOperations.DiffersOnlyInOuterSpaces(PathUtil.LastName(old), newName))
            {
                // Removing a leading space, for example: Windows' copy engine would say the names are the same.
                await FileOperations.RenameDirectlyAsync(old, newName);
                completed = true;
            }
            else
            {
                completed = await FileOperations.RenameAsync(old, newName, Handle);
            }
        }
        catch (Exception ex)
        {
            _messageLabel.Text = T("名前を変更できませんでした", "Could not rename");
            MessageBox.Show(this, T($"名前を変更できませんでした。\n\n{ex.Message}", $"Could not rename.\n\n{ex.Message}"), "TuckIn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (IsDisposed) return;

        bool renamed = completed && (File.Exists(newPath) || Directory.Exists(newPath));
        if (renamed)
        {
            foreach (var child in MdiChildren.OfType<ExplorerChildForm>()) child.NotifyRenamed(old, newPath);
        }
        NotifyChanged(new[] { parent }, parent, renamed ? new[] { newName } : null);
        _messageLabel.Text = renamed ? T($"名前を「{newName}」に変更しました", $"Renamed to \"{newName}\"") : T("名前を変更しませんでした", "Not renamed");
    }

    /// <summary>Tells every folder window that <paramref name="folders"/> changed.</summary>
    public void NotifyChanged(IEnumerable<string> folders, string? selectIn = null, IReadOnlyList<string>? selectNames = null)
    {
        var list = folders.Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var child in MdiChildren.OfType<ExplorerChildForm>()) child.NotifyChanged(list, selectIn, selectNames);
    }

    // ---- keys while editing a name -----------------------------------------------------------

    [DllImport("user32.dll")]
    private static extern IntPtr GetFocus();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder className, int maxCount);

    /// <summary>True while a text box (such as an in-place name editor) has the keyboard focus.</summary>
    private static bool IsTextEditing()
    {
        var hwnd = GetFocus();
        if (hwnd == IntPtr.Zero) return false;
        var name = new System.Text.StringBuilder(64);
        GetClassName(hwnd, name, name.Capacity);
        return name.ToString().Contains("EDIT", StringComparison.OrdinalIgnoreCase);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // While a name is being edited, Delete, F2, Ctrl+C / X / V / A and the like belong to the
        // edit box, not to the menu commands.
        if (IsTextEditing()) return false;
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private static HashSet<string> ListNames(string folder)
    {
        try
        {
            return new HashSet<string>(Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName)!, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    // ---- clipboard ------------------------------------------------------------------------

    /// <summary>Copies the selected items of the active window, one per line.</summary>
    public void CopyPaths(bool fullPath)
    {
        if (ActiveMdiChild is not IFileWindow window) return;
        var paths = window.GetTargetPaths();
        if (paths.Count == 0)
        {
            SystemSounds.Beep.Play();
            return;
        }
        var lines = fullPath ? paths : paths.Select(p => Path.GetFileName(Path.TrimEndingDirectorySeparator(p))).ToList();
        CopyLines(lines, fullPath);
    }

    public void CopyLines(IReadOnlyList<string> lines, bool fullPaths)
    {
        try
        {
            Clipboard.SetDataObject(string.Join("\r\n", lines), true, 5, 100);
            _messageLabel.Text = fullPaths
                ? T($"{lines.Count} 件のフルパスをコピーしました", lines.Count == 1 ? "Copied 1 full path" : $"Copied {lines.Count} full paths")
                : T($"{lines.Count} 件のファイル名をコピーしました", lines.Count == 1 ? "Copied 1 file name" : $"Copied {lines.Count} file names");
        }
        catch (ExternalException)
        {
            _messageLabel.Text = T("クリップボードにコピーできませんでした（ほかのアプリが使用中です）", "Could not copy to the clipboard (another app is using it)");
        }
    }

    // ---- status bar -------------------------------------------------------------------------

    private void OnActiveChildChanged()
    {
        if (_statusSource != null) _statusSource.StatusChanged -= OnChildStatusChanged;
        _statusSource = ActiveMdiChild as IFileWindow;
        if (_statusSource != null) _statusSource.StatusChanged += OnChildStatusChanged;
        _countLabel.SetCounts(_statusSource?.Counts);
        _statusLabel.Text = _statusSource?.StatusText ?? "";
        UpdateDriveStatus();
    }

    private void OnChildStatusChanged(object? sender, EventArgs e)
    {
        if (sender != _statusSource) return;
        _countLabel.SetCounts(_statusSource!.Counts);
        _statusLabel.Text = _statusSource.StatusText;
        UpdateDriveStatus(); // after going to another folder (asks again only when the folder has changed)
    }

    // ---- session ---------------------------------------------------------------------------

    private void ApplyMainBounds()
    {
        if (_settings.MainWindow?.ToRectangle() is { Width: > 200, Height: > 150 } rect &&
            Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(rect)))
        {
            StartPosition = FormStartPosition.Manual;
            Bounds = rect;
            if (_settings.MainMaximized) WindowState = FormWindowState.Maximized;
        }
        else
        {
            StartPosition = FormStartPosition.WindowsDefaultLocation;
            Size = new Size(LogicalToDeviceUnits(1280), LogicalToDeviceUnits(800));
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        RestoreSession();
        StartUpdateCheckAtStartup();
    }

    private void RestoreSession()
    {
        if (_startupFolders.Count > 0)
        {
            foreach (var folder in _startupFolders) OpenExplorer(folder);
            LayoutMdi(MdiLayout.TileVertical);
            return;
        }

        var states = _settings.Windows.Where(w => w.Path.Length > 0).ToList();
        if (states.Count == 0)
        {
            OpenExplorer(FolderTreeView.HomePath);
            LayoutMdi(MdiLayout.TileVertical);
            return;
        }

        OpenFolderWindows(states, _settings.ActiveWindow);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel) return;

        _settings.MainMaximized = WindowState == FormWindowState.Maximized;
        _settings.MainWindow = WindowRect.From(NormalBounds);
        (_settings.Windows, _settings.ActiveWindow) = CaptureFolderWindows();
        SaveSettings();
    }

    private void SaveSettings() => _settings.Save(_dataDir);
}
