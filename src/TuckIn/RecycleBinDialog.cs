namespace TuckIn;

/// <summary>
/// ファイル → ごみ箱の整理: each drive's Recycle Bin against the maximum size Windows has for it. Windows
/// does not always keep a bin within that size; for one drive at a time, on the user's say-so, the oldest
/// items are deleted permanently until the bin fits again. Nothing happens on its own.
/// </summary>
internal sealed class RecycleBinDialog : Form
{
    private readonly ListView _list;
    private readonly Button _trim;
    private readonly Label _detail;
    private List<DriveRecycleBin> _bins = new();

    public RecycleBinDialog()
    {
        Text = T("ごみ箱の整理", "Organize the Recycle Bin");
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(640, 360);
        MinimumSize = new Size(520, 300);

        var intro = new Label
        {
            Text = T("ドライブごとのごみ箱の大きさと、Windows に設定されている最大サイズです。ごみ箱は最大サイズを超えることがあります。",
                     "The size of each drive's Recycle Bin and the maximum size set in Windows. A Recycle Bin can grow past its maximum size."),
            AutoSize = true,
            MaximumSize = new Size(600, 0),
            Dock = DockStyle.Top,
            Padding = new Padding(0, 0, 0, 8),
        };

        _list = new ListView
        {
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false,
            MultiSelect = false,
            Dock = DockStyle.Fill,
        };
        _list.Columns.Add(T("ドライブ", "Drive"), 150);
        _list.Columns.Add(T("最大サイズ", "Maximum"), 100, HorizontalAlignment.Right);
        _list.Columns.Add(T("ごみ箱の中", "In the bin"), 100, HorizontalAlignment.Right);
        _list.Columns.Add(T("項目数", "Items"), 70, HorizontalAlignment.Right);
        _list.Columns.Add(T("超えている分", "Over by"), 100, HorizontalAlignment.Right);
        _list.SelectedIndexChanged += (_, _) => ShowSelected();

        _detail = new Label { AutoSize = true, MaximumSize = new Size(600, 0), Dock = DockStyle.Bottom, Padding = new Padding(0, 8, 0, 0) };

        _trim = new Button { Text = T("古いものを完全に削除して最大サイズ内にする(&D)...", "&Delete the Oldest to Fit..."), AutoSize = true, Enabled = false };
        _trim.Click += (_, _) => Trim();
        var refresh = new Button { Text = T("最新の情報に更新(&R)", "&Refresh"), AutoSize = true };
        refresh.Click += (_, _) => Reload();
        var close = new Button { Text = T("閉じる", "Close"), AutoSize = true, MinimumSize = new Size(88, 0), DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
        buttons.Controls.Add(close);
        buttons.Controls.Add(refresh);
        buttons.Controls.Add(_trim);

        var root = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        root.Controls.Add(_list);
        root.Controls.Add(intro);
        root.Controls.Add(_detail);
        root.Controls.Add(buttons);
        Controls.Add(root);
        CancelButton = close;
        Shown += (_, _) => Reload();
    }

    /// <summary>After OK: the drive and the oldest items to delete permanently, which the user confirmed.</summary>
    public DriveRecycleBin? ChosenBin { get; private set; }
    public IReadOnlyList<RecycledItem> ChosenItems { get; private set; } = Array.Empty<RecycledItem>();

    private DriveRecycleBin? Selected => _list.SelectedIndices.Count > 0 ? _bins[_list.SelectedIndices[0]] : null;

    private void Reload()
    {
        string? keep = Selected?.Drive;
        UseWaitCursor = true;
        try
        {
            _bins = RecycleBins.Scan();
        }
        finally
        {
            UseWaitCursor = false;
        }
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var bin in _bins)
        {
            string name = bin.Label.Length > 0 ? $"{bin.Drive} ({bin.Label})" : bin.Drive;
            var row = new ListViewItem(new[]
            {
                name,
                bin.Limit is { } limit ? Fmt.ShortSize(limit) : T("設定なし", "Not set"),
                Fmt.ShortSize(bin.Size),
                Fmt.Count(bin.Items.Count),
                bin.Over > 0 ? Fmt.ShortSize(bin.Over) : "",
            });
            if (bin.Over > 0) row.ForeColor = Color.Firebrick;
            _list.Items.Add(row);
        }
        _list.EndUpdate();
        int index = _bins.FindIndex(b => b.Drive == keep);
        if (index < 0) index = _bins.FindIndex(b => b.Over > 0);
        if (index >= 0) _list.Items[index].Selected = true;
        ShowSelected();
    }

    private void ShowSelected()
    {
        var bin = Selected;
        var items = bin?.OldestOverLimit() ?? Array.Empty<RecycledItem>();
        _trim.Enabled = items.Count > 0;
        _detail.Text = bin == null ? ""
            : bin.Limit == null ? T($"{bin.Drive} のごみ箱には最大サイズが設定されていないため、整理できません。", $"{bin.Drive} has no maximum size set for its Recycle Bin, so it cannot be organized here.")
            : items.Count == 0 ? T($"{bin.Drive} のごみ箱は最大サイズ内です。", $"The Recycle Bin on {bin.Drive} is within its maximum size.")
            : T($"古いものから {Fmt.Items(items.Count)}（{Fmt.ShortSize(items.Sum(i => i.Size))}、{Day(items[0].Deleted)}〜{Day(items[^1].Deleted)} にごみ箱に移したもの）を完全に削除すると、最大サイズ内になります。",
                $"Deleting the oldest {Fmt.Items(items.Count)} ({Fmt.ShortSize(items.Sum(i => i.Size))}, moved to the Recycle Bin {Day(items[0].Deleted)}–{Day(items[^1].Deleted)}) permanently brings it within its maximum size.");
    }

    private static string Day(DateTime d) => d.ToString("yyyy'/'MM'/'dd", System.Globalization.CultureInfo.InvariantCulture);

    private void Trim()
    {
        if (Selected is not { } bin) return;
        var items = bin.OldestOverLimit();
        if (items.Count == 0) return;
        string total = Fmt.ShortSize(items.Sum(i => i.Size));
        var answer = MessageBox.Show(this,
            T($"{bin.Drive} のごみ箱から、古いもの {Fmt.Items(items.Count)}（{total}）を完全に削除します。\n" +
              $"{Day(items[0].Deleted)}〜{Day(items[^1].Deleted)} にごみ箱に移したものです。\n\n完全に削除したものは元に戻せません。続けますか?",
              $"{Fmt.Items(items.Count)} ({total}), the oldest in the Recycle Bin on {bin.Drive}, will be deleted permanently.\n" +
              $"They were moved to the Recycle Bin {Day(items[0].Deleted)}–{Day(items[^1].Deleted)}.\n\nThis cannot be undone. Continue?"),
            Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return;
        ChosenBin = bin;
        ChosenItems = items;
        DialogResult = DialogResult.OK;
    }
}
