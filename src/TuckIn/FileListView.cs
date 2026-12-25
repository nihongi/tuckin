namespace TuckIn;

/// <summary>
/// Owner-drawn folder listing. Items flow top to bottom and wrap into the next column
/// (like Explorer's "List" view), and each item shows icon, name, extension, size and date.
/// A fixed number of columns fills the width; extra columns scroll horizontally.
/// </summary>
#pragma warning disable WFO5003 // IAsyncDropTarget is marked experimental; see DropCompletion
internal sealed class FileListView : Control, IAsyncDropTarget
#pragma warning restore WFO5003
{
    private static readonly Color ReadOnlyColor = Color.FromArgb(0, 128, 0);
    private static readonly Color InactiveSelectionBack = Color.FromArgb(0xD9, 0xD9, 0xD9);

    private const TextFormatFlags BaseFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
                                              TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;

    private readonly HScrollBar _hbar;
    private List<FileEntry> _items = new();
    private bool[] _sel = Array.Empty<bool>();
    private int _focus = -1;
    private int _anchor = -1;
    // While nothing is focused: where the focused item was before it went away (deleted, moved), so that
    // the keyboard goes on from there. Nothing is selected or drawn for it. -1 when there is no such place.
    private int _resume = -1;
    private int _rows = 1;
    private int _rowHeight = 18;
    private int _colWidth = 200;
    private int _visibleCols = 2;
    private int _firstCol;
    private int _columnsPerView = 2;
    private int _charWidth = 7;
    private int _iconSize = 16;

    private Point _mouseDownPoint;
    private int _pendingSingleSelect = -1;
    private bool _dragArmed;
    private string _typeAhead = "";
    private long _typeAheadTick;

    private DropData? _dragData;
    private string? _dropTarget;
    private int _dropIndex = -1;
    private long _lastAutoScroll;

    public event EventHandler<FileEntry>? ItemActivated;
    public event EventHandler? SelectionChanged;
    public event EventHandler? NavigateUpRequested;

    /// <summary>Files dropped on the list: into the folder item under the cursor, else into <see cref="FolderPath"/>.</summary>
    public event EventHandler<FilesDroppedEventArgs>? FilesDropped;

    public FileListView()
    {
        _activation = new LateActivation(this);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        AllowDrop = true;
        BackColor = SystemColors.Window;
        ForeColor = SystemColors.WindowText;
        _hbar = new HScrollBar { Dock = DockStyle.Bottom, Visible = false, TabStop = false };
        _hbar.ValueChanged += (_, _) =>
        {
            if (_firstCol == _hbar.Value) return;
            _firstCol = _hbar.Value;
            Invalidate();
        };
        Controls.Add(_hbar);
        UpdateMetrics();
        IconCache.Shared.FileIconLoaded += OnFileIconLoaded;
    }

    // ---- public API -------------------------------------------------------------------

    public IReadOnlyList<FileEntry> Items => _items;

    /// <summary>The folder being shown; drops on empty space go here.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? FolderPath { get; set; }

    /// <summary>
    /// Whether the last context-menu request was on an item (true) or on empty space (false),
    /// so the menu can offer item commands or folder commands such as paste.
    /// </summary>
    public bool ContextOnItem { get; private set; }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int ColumnsPerView
    {
        get => _columnsPerView;
        set
        {
            _columnsPerView = Math.Clamp(value, 1, 8);
            Relayout();
            if (_focus >= 0) EnsureVisible(_focus);
            Invalidate();
        }
    }

    public FileEntry? FocusedItem => _focus >= 0 && _focus < _items.Count ? _items[_focus] : null;

    /// <summary>Selected items in display order, without "..".</summary>
    public List<FileEntry> SelectedItems
    {
        get
        {
            var list = new List<FileEntry>();
            for (int i = 0; i < _items.Count; i++)
                if (_sel[i] && !_items[i].IsParent) list.Add(_items[i]);
            return list;
        }
    }

    /// <summary>Whether the focused item is also selected (highlighted).</summary>
    public bool FocusedIsSelected => _focus >= 0 && _focus < _items.Count && _sel[_focus];

    /// <summary>
    /// Replaces the listing. With <paramref name="selectNames"/> null (a fresh folder) only
    /// <paramref name="focusName"/> is selected, such as the folder just left when going up, and
    /// without it nothing is selected or focused. Otherwise exactly those names are selected (a refresh);
    /// when the focused item is gone, nothing takes its place, so that no other item gets selected.
    /// </summary>
    public void SetItems(List<FileEntry> items, string? focusName, IEnumerable<string>? selectNames)
    {
        HideNameTip();
        // A refresh keeps the view: the item at the top left, and the focused item if it was in view.
        string? topName = null;
        string? oldFocusName = null;
        bool focusWasInView = false;
        if (selectNames != null)
        {
            if (TopIndex is var top and >= 0) topName = _items[top].Name;
            oldFocusName = FocusedItem?.Name;
            focusWasInView = IsInView(_focus);
        }
        var oldItems = _items;
        int oldPosition = _focus >= 0 ? _focus : _resume;
        _items = items;
        _sel = new bool[items.Count];
        // A double-click that opened a folder leaves a pending "select on mouse up" for an index of
        // the old list; it must not be applied to the new one.
        _pendingSingleSelect = -1;
        _dragArmed = false;
        _focus = -1;
        if (focusName != null)
            _focus = items.FindIndex(x => string.Equals(x.Name, focusName, StringComparison.OrdinalIgnoreCase));
        _resume = selectNames != null && _focus < 0 ? PositionAfterRefresh(oldItems, oldPosition, items) : -1;

        if (selectNames != null)
        {
            var set = new HashSet<string>(selectNames, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < items.Count; i++)
                _sel[i] = set.Contains(items[i].Name);
        }
        // A fresh folder selects the item it was asked to focus.
        if (_focus >= 0 && selectNames == null) _sel[_focus] = true;

        _anchor = _focus;
        if (selectNames == null) _firstCol = 0;
        // When the top-left item is gone, the column stays as it was.
        Relayout(topName == null ? -1 : items.FindIndex(x => string.Equals(x.Name, topName, StringComparison.OrdinalIgnoreCase)));
        // Scroll to the focused item for a new folder, a new focus (such as items just pasted), or
        // when it was in view; not when the list was scrolled away from it, so that files appearing
        // during a copy do not pull the view back.
        bool newFocus = !string.Equals(FocusedItem?.Name, oldFocusName, StringComparison.OrdinalIgnoreCase);
        if (_focus >= 0 && (selectNames == null || newFocus || focusWasInView)) EnsureVisible(_focus);
        Changed();
    }

    /// <summary>
    /// The index in <paramref name="items"/> of the item at <paramref name="position"/> in the old listing or,
    /// when it is gone, of the nearest one after it that is still there (else before it); -1 if there is none.
    /// </summary>
    private static int PositionAfterRefresh(List<FileEntry> oldItems, int position, List<FileEntry> items)
    {
        if (position < 0 || position >= oldItems.Count) return -1;
        var indexOf = new Dictionary<string, int>(items.Count, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < items.Count; i++) indexOf.TryAdd(items[i].Name, i);
        for (int i = position; i < oldItems.Count; i++)
            if (indexOf.TryGetValue(oldItems[i].Name, out int after)) return after;
        for (int i = position - 1; i >= 0; i--)
            if (indexOf.TryGetValue(oldItems[i].Name, out int before)) return before;
        return -1;
    }

    public void SelectAll()
    {
        for (int i = 0; i < _items.Count; i++) _sel[i] = !_items[i].IsParent;
        Changed();
    }

    /// <summary>Clears the selection; the focus stays where it is.</summary>
    public void SelectNone()
    {
        Array.Clear(_sel);
        _anchor = _focus;
        Changed();
    }

    // ---- layout -----------------------------------------------------------------------

    private void UpdateMetrics()
    {
        _iconSize = LogicalToDeviceUnits(16);
        _charWidth = Math.Max(1, TextRenderer.MeasureText("0000000000", Font, Size.Empty, TextFormatFlags.NoPadding).Width / 10);
        _rowHeight = Math.Max(Font.Height, _iconSize) + LogicalToDeviceUnits(2);
    }

    private int ListAreaHeight => ClientSize.Height - (_hbar.Visible ? _hbar.Height : 0);

    /// <summary>The item at the top left of the view, or -1 when the list is empty.</summary>
    private int TopIndex => _items.Count == 0 ? -1 : Math.Min(_firstCol * _rows, _items.Count - 1);

    private bool IsInView(int index) =>
        index >= 0 && index < _items.Count && index / _rows >= _firstCol && index / _rows < _firstCol + _visibleCols;

    /// <summary>
    /// Lays out again after the size or the font changed, keeping the view: the number of rows per column
    /// may change (for example when a banner appears above the list), so the item at the top left stays in
    /// the leftmost column rather than the column number staying the same, and a focused item that was in
    /// view stays in view.
    /// </summary>
    private void RelayoutKeepingView()
    {
        int top = TopIndex;
        bool focusWasInView = IsInView(_focus);
        Relayout(top);
        if (focusWasInView) EnsureVisible(_focus);
    }

    /// <summary>Computes rows and columns; with <paramref name="topIndex"/>, scrolls so that item is in the leftmost column.</summary>
    private void Relayout(int topIndex = -1)
    {
        int n = _items.Count;
        int width = Math.Max(1, ClientSize.Width);
        int minColWidth = _charWidth * 40;
        _visibleCols = Math.Max(1, Math.Min(_columnsPerView, width / Math.Max(1, minColWidth)));
        _colWidth = Math.Max(1, width / _visibleCols);

        int height = ClientSize.Height;
        _rows = Math.Max(1, height / _rowHeight);
        int cols = n == 0 ? 0 : (n + _rows - 1) / _rows;
        bool needBar = cols > _visibleCols;
        if (needBar)
        {
            _rows = Math.Max(1, (height - _hbar.Height) / _rowHeight);
            cols = (n + _rows - 1) / _rows;
        }

        if (needBar)
        {
            if (topIndex >= 0) _firstCol = topIndex / _rows;
            int maxFirst = cols - _visibleCols;
            _firstCol = Math.Clamp(_firstCol, 0, maxFirst);
            _hbar.Minimum = 0;
            _hbar.Maximum = cols - 1;
            _hbar.LargeChange = _visibleCols;
            _hbar.SmallChange = 1;
            _hbar.Value = _firstCol;
        }
        else
        {
            _firstCol = 0;
        }
        _hbar.Visible = needBar;
    }

    private int MaxFirstCol
    {
        get
        {
            int cols = _items.Count == 0 ? 0 : (_items.Count + _rows - 1) / _rows;
            return Math.Max(0, cols - _visibleCols);
        }
    }

    private void SetFirstCol(int value)
    {
        value = Math.Clamp(value, 0, MaxFirstCol);
        if (value == _firstCol) return;
        HideNameTip();
        EndRename(commit: true); // the edit box would no longer sit over its item
        _firstCol = value;
        if (_hbar.Visible) _hbar.Value = value;
        Invalidate();
    }

    private void EnsureVisible(int index)
    {
        int col = index / _rows;
        if (col < _firstCol) SetFirstCol(col);
        else if (col >= _firstCol + _visibleCols) SetFirstCol(col - _visibleCols + 1);
    }

    /// <summary>
    /// Where a context menu should appear, in screen coordinates: at the mouse when it was opened
    /// by right-clicking, otherwise just below the focused item.
    /// </summary>
    public Point ContextMenuPoint
    {
        get
        {
            if (!_contextFromKeyboard) return MousePosition;
            int index = Math.Max(0, _focus >= 0 ? _focus : _resume);
            int col = Math.Clamp(index / Math.Max(1, _rows) - _firstCol, 0, Math.Max(0, _visibleCols - 1));
            int row = index % Math.Max(1, _rows);
            return PointToScreen(new Point(col * _colWidth + _rowHeight * 2, (row + 1) * _rowHeight));
        }
    }

    private bool _contextFromKeyboard;

    public int HitTest(Point p)
    {
        if (p.X < 0 || p.Y < 0 || p.Y >= _rows * _rowHeight || p.Y >= ListAreaHeight) return -1;
        int c = p.X / _colWidth;
        if (c >= _visibleCols) return -1;
        int index = (_firstCol + c) * _rows + p.Y / _rowHeight;
        return index < _items.Count ? index : -1;
    }

    protected override void OnClientSizeChanged(EventArgs e)
    {
        base.OnClientSizeChanged(e);
        HideNameTip();
        RelayoutKeepingView();
        Invalidate();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        UpdateMetrics();
        RelayoutKeepingView();
        Invalidate();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        UpdateMetrics();
        Relayout();
        Invalidate();
    }

    // ---- painting ---------------------------------------------------------------------

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        using (var back = new SolidBrush(BackColor)) g.FillRectangle(back, ClientRectangle);

        // From the last item to the first: the icons asked for last are read first, so they appear from the top.
        int first = _firstCol * _rows;
        for (int index = Math.Min(first + _visibleCols * _rows, _items.Count) - 1; index >= first; index--)
        {
            var rect = CellRect(index);
            if (rect.IntersectsWith(e.ClipRectangle)) DrawItem(g, index, rect);
        }
    }

    /// <summary>A file's own icon has been read in the background: draws that file again if it is in view.</summary>
    private void OnFileIconLoaded(object? sender, string path)
    {
        int first = _firstCol * _rows;
        int end = Math.Min(first + _visibleCols * _rows, _items.Count);
        for (int i = first; i < end; i++)
        {
            if (!string.Equals(_items[i].FullPath, path, StringComparison.OrdinalIgnoreCase)) continue;
            Invalidate(CellRect(i));
            return;
        }
    }

    private Color ItemColor(FileEntry item)
    {
        if (item.IsParent) return ForeColor;
        if ((item.Attributes & FileAttributes.Hidden) != 0) return SystemColors.GrayText;
        if ((item.Attributes & FileAttributes.ReadOnly) != 0) return ReadOnlyColor;
        return ForeColor;
    }

    /// <summary>Where the parts of an item go in its cell. Date and Size are empty when the cell is too narrow for them.</summary>
    private readonly record struct CellLayout(Rectangle Inner, Rectangle Icon, Rectangle Date, Rectangle Size, Rectangle Ext, Rectangle Name);

    private int MeasureText(Graphics? g, string text)
    {
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        return g != null ? TextRenderer.MeasureText(g, text, Font, Size.Empty, flags).Width : TextRenderer.MeasureText(text, Font, Size.Empty, flags).Width;
    }

    /// <summary>The layout of <paramref name="item"/> in <paramref name="rect"/>, shared by painting and the name tooltip.</summary>
    private CellLayout CellLayoutOf(FileEntry item, Rectangle rect, Graphics? g)
    {
        int gapX = LogicalToDeviceUnits(3);
        var inner = new Rectangle(rect.X + gapX, rect.Y, rect.Width - gapX * 2, rect.Height);
        int pad = LogicalToDeviceUnits(2);
        int x = inner.X + pad;
        var icon = new Rectangle(x, inner.Y + (inner.Height - _iconSize) / 2, _iconSize, _iconSize);
        x += _iconSize + pad * 2;

        int gap = _charWidth;
        int dateW = _charWidth * 16, sizeW = _charWidth * 15, extW = _charWidth * 10, minNameW = _charWidth * 12;
        int right = inner.Right - pad;
        bool showDate = right - x - (extW + sizeW + dateW + gap * 3) >= minNameW;
        bool showSize = showDate || right - x - (extW + sizeW + gap * 2) >= minNameW;

        var date = Rectangle.Empty;
        if (showDate)
        {
            date = new Rectangle(right - dateW, inner.Y, dateW, inner.Height);
            right -= dateW + gap;
        }
        var size = Rectangle.Empty;
        if (showSize)
        {
            size = new Rectangle(right - sizeW, inner.Y, sizeW, inner.Height);
            right -= sizeW + gap;
        }

        int nameLeft = x;
        int extLeft = right - extW;
        var ext = Rectangle.Empty;
        if (item.Extension.Length > 0)
        {
            // A long extension (or a whole ".gitignore") spills left into the name area.
            int textW = MeasureText(g, item.Extension);
            int start = textW > extW ? Math.Max(nameLeft, right - textW) : extLeft;
            ext = new Rectangle(start, inner.Y, Math.Max(0, right - start), inner.Height);
            extLeft = Math.Min(extLeft, start);
        }
        var name = new Rectangle(nameLeft, inner.Y, Math.Max(0, extLeft - gap - nameLeft), inner.Height);
        return new CellLayout(inner, icon, date, size, ext, name);
    }

    /// <summary>The cell of item <paramref name="index"/> in client coordinates (it may be scrolled out of view).</summary>
    private Rectangle CellRect(int index) =>
        new((index / _rows - _firstCol) * _colWidth, index % _rows * _rowHeight, _colWidth, _rowHeight);

    /// <summary>Whether the name or the extension of item <paramref name="index"/> is cut short with "…" (or not shown).</summary>
    private bool IsNameCut(int index)
    {
        var item = _items[index];
        if (item.IsParent) return false;
        var cell = CellLayoutOf(item, CellRect(index), null);
        bool Cut(string text, Rectangle r) => text.Length > 0 && MeasureText(null, text) > r.Width;
        return Cut(item.BaseName, cell.Name) || Cut(item.Extension, cell.Ext);
    }

    private void DrawItem(Graphics g, int index, Rectangle rect)
    {
        var item = _items[index];
        var cell = CellLayoutOf(item, rect, g);
        var inner = cell.Inner;
        var fore = ItemColor(item);

        if (_sel[index])
        {
            using var b = new SolidBrush(Focused ? SystemColors.Highlight : InactiveSelectionBack);
            g.FillRectangle(b, inner);
            if (Focused) fore = SystemColors.HighlightText;
        }
        if (index == _focus && Focused) ControlPaint.DrawFocusRectangle(g, inner);
        if (index == _dropIndex)
        {
            using var dropBack = new SolidBrush(Color.FromArgb(60, SystemColors.Highlight));
            using var dropPen = new Pen(SystemColors.Highlight);
            g.FillRectangle(dropBack, inner);
            g.DrawRectangle(dropPen, inner.X, inner.Y, inner.Width - 1, inner.Height - 1);
        }

        var icon = IconCache.Shared.Get(item.FullPath, item.IsDirectory);
        if (icon != null) g.DrawIcon(icon, cell.Icon);

        // Shares of a network computer have no date; their column stays empty.
        if (!cell.Date.IsEmpty && item.LastWriteTime != default)
            TextRenderer.DrawText(g, Fmt.Date(item.LastWriteTime), Font, cell.Date, fore, BaseFlags | TextFormatFlags.Right);
        if (!cell.Size.IsEmpty)
            TextRenderer.DrawText(g, Fmt.Size(item.IsDirectory, item.Size), Font, cell.Size, fore, BaseFlags | TextFormatFlags.Right);
        if (cell.Ext.Width > 0)
            TextRenderer.DrawText(g, item.Extension, Font, cell.Ext, fore, BaseFlags | TextFormatFlags.EndEllipsis);
        if (item.BaseName.Length > 0 && cell.Name.Width > 0)
            TextRenderer.DrawText(g, item.BaseName, Font, cell.Name, fore, BaseFlags | TextFormatFlags.EndEllipsis);
    }

    // ---- tooltip for names cut short ----------------------------------------------------

    private readonly ToolTip _nameTip = new() { ShowAlways = true, UseAnimation = false, UseFading = false };
    private System.Windows.Forms.Timer? _nameTipTimer;
    private int _nameTipIndex = -1;

    /// <summary>
    /// Follows the mouse: over an item whose name is cut short with "…", the whole name appears after
    /// the usual hover delay. Names that fit get no tooltip.
    /// </summary>
    private void TrackNameTip(Point p)
    {
        int index = HitTest(p);
        if (index == _nameTipIndex) return;
        HideNameTip();
        _nameTipIndex = index;
        if (index < 0 || !IsNameCut(index)) return;
        if (_nameTipTimer == null)
        {
            _nameTipTimer = new System.Windows.Forms.Timer { Interval = SystemInformation.MouseHoverTime + 100 };
            _nameTipTimer.Tick += (_, _) =>
            {
                _nameTipTimer.Stop();
                if (_nameTipIndex < 0 || _nameTipIndex >= _items.Count || HitTest(PointToClient(MousePosition)) != _nameTipIndex) return;
                var cell = CellLayoutOf(_items[_nameTipIndex], CellRect(_nameTipIndex), null);
                _nameTip.Show(_items[_nameTipIndex].Name, this, cell.Name.X, cell.Inner.Bottom + LogicalToDeviceUnits(2));
            };
        }
        _nameTipTimer.Start();
    }

    private void HideNameTip()
    {
        _nameTipTimer?.Stop();
        _nameTipIndex = -1;
        // Hide needs the window handle; asking for it before the list is shown would create it early.
        if (IsHandleCreated) _nameTip.Hide(this);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        HideNameTip();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            IconCache.Shared.FileIconLoaded -= OnFileIconLoaded;
            _nameTipTimer?.Dispose();
            _nameTip.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    // ---- selection helpers ------------------------------------------------------------

    private void Changed()
    {
        Invalidate();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SelectOnly(int index)
    {
        Array.Clear(_sel);
        if (index >= 0 && index < _sel.Length) _sel[index] = true;
    }

    private void SelectRange(int from, int to, bool additive)
    {
        if (!additive) Array.Clear(_sel);
        for (int i = Math.Min(from, to); i <= Math.Max(from, to); i++) _sel[i] = true;
    }

    private void MoveFocus(int target, bool shift, bool ctrl)
    {
        if (_items.Count == 0) return;
        target = Math.Clamp(target, 0, _items.Count - 1);
        if (shift)
        {
            SelectRange(_anchor < 0 ? target : _anchor, target, additive: ctrl);
        }
        else if (!ctrl)
        {
            SelectOnly(target);
            _anchor = target;
        }
        _focus = target;
        EnsureVisible(target);
        Changed();
    }

    // ---- mouse ------------------------------------------------------------------------

    private readonly LateActivation _activation;

    private const int WM_LBUTTONDOWN = 0x201;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == LateActivation.WM_MOUSEACTIVATE && _activation.Handle(ref m, CanDragAt)) return;
        if (m.Msg == WM_LBUTTONDOWN)
        {
            var message = m;
            _activation.HandlePress(() => base.WndProc(ref message));
            m.Result = message.Result;
            return;
        }
        base.WndProc(ref m);
    }

    private bool CanDragAt(Point pt) => HitTest(pt) is >= 0 and var index && !_items[index].IsParent;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        HideNameTip();
        if (!Focused) Focus();
        int index = HitTest(e.Location);
        var mods = ModifierKeys;
        _pendingSingleSelect = -1;
        _dragArmed = false;

        if (e.Button == MouseButtons.Left)
        {
            if (index < 0)
            {
                if ((mods & (Keys.Control | Keys.Shift)) == 0)
                {
                    Array.Clear(_sel);
                    Changed();
                }
                return;
            }
            if ((mods & Keys.Shift) != 0)
            {
                SelectRange(_anchor < 0 ? index : _anchor, index, additive: (mods & Keys.Control) != 0);
            }
            else if ((mods & Keys.Control) != 0)
            {
                _sel[index] = !_sel[index];
                _anchor = index;
            }
            else
            {
                // Clicking an already selected item keeps the selection so it can be dragged;
                // it collapses to that item on mouse up if no drag starts.
                if (_sel[index]) _pendingSingleSelect = index;
                else SelectOnly(index);
                _anchor = index;
            }
            _focus = index;
            _dragArmed = _sel[index];
            _mouseDownPoint = e.Location;
            Changed();
        }
        else if (e.Button == MouseButtons.Right)
        {
            ContextOnItem = index >= 0 && !_items[index].IsParent;
            _contextFromKeyboard = false;
            if (index < 0)
            {
                Array.Clear(_sel);
                Changed();
                return;
            }
            if (!_sel[index])
            {
                SelectOnly(index);
                _anchor = index;
            }
            _focus = index;
            Changed();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Button == MouseButtons.None) TrackNameTip(e.Location);
        if (!_dragArmed || e.Button != MouseButtons.Left) return;
        var drag = SystemInformation.DragSize;
        if (Math.Abs(e.X - _mouseDownPoint.X) < drag.Width && Math.Abs(e.Y - _mouseDownPoint.Y) < drag.Height) return;
        _dragArmed = false;
        _pendingSingleSelect = -1;
        var paths = SelectedItems.Select(x => x.FullPath).ToArray();
        if (paths.Length == 0) return;
        DropCompletion.DoOwnDrag(this, new DataObject(DataFormats.FileDrop, paths),
            DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link, fromBehind: _activation.DragStarts());
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left && _pendingSingleSelect >= 0)
        {
            SelectOnly(_pendingSingleSelect);
            Changed();
        }
        _pendingSingleSelect = -1;
        _dragArmed = false;
        if (e.Button == MouseButtons.Left) _activation.Released();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left) return;
        int index = HitTest(e.Location);
        if (index >= 0) ItemActivated?.Invoke(this, _items[index]);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int notches = e.Delta / 120;
        if (notches != 0) SetFirstCol(_firstCol - notches);
    }

    // ---- inline rename --------------------------------------------------------------------

    private InlineNameEditor? _editor;

    /// <summary>Raised when the user finishes editing a name with a different, valid name.</summary>
    public event EventHandler<RenameRequestedEventArgs>? RenameRequested;

    /// <summary>Starts editing the focused item's name in place (F2), when it is selected.</summary>
    public void BeginRename()
    {
        if (FocusedItem is not { IsParent: false } item || !FocusedIsSelected) return;
        EndRename(commit: false);
        EnsureVisible(_focus);

        int col = _focus / _rows - _firstCol;
        int row = _focus % _rows;
        int gapX = LogicalToDeviceUnits(3);
        int left = col * _colWidth + gapX + LogicalToDeviceUnits(2) * 3 + _iconSize;
        int right = (col + 1) * _colWidth - gapX;
        var bounds = new Rectangle(left, row * _rowHeight - 1, Math.Max(_charWidth * 12, right - left), _rowHeight + 2);
        // Like Explorer, a file's name is selected without its extension.
        var editor = new InlineNameEditor(this, bounds, Font, item.Name, selectBaseName: !item.IsDirectory,
            newName => RenameRequested?.Invoke(this, new RenameRequestedEventArgs(item.FullPath, newName)));
        editor.Closed += (_, _) =>
        {
            if (_editor == editor) _editor = null;
        };
        _editor = editor;
    }

    private void EndRename(bool commit) => _editor?.End(commit);

    // ---- drop target --------------------------------------------------------------------

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        _dragData = DropData.From(e.Data);
        UpdateDrop(e);
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        UpdateDrop(e);
    }

    protected override void OnDragLeave(EventArgs e)
    {
        base.OnDragLeave(e);
        EndDrop();
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        DropCompletion.WaitInDrop(Drop(e));
    }

#pragma warning disable WFO5003 // IAsyncDropTarget is marked experimental; see DropCompletion
    // Drops from sources that support asynchronous drops (File Explorer) come here, on a thread-pool thread, instead of OnDragDrop.
    void IAsyncDropTarget.OnAsyncDragDrop(DragEventArgs e) => DropCompletion.RunAsyncDrop(this, e, Drop);
#pragma warning restore WFO5003

    /// <summary>Starts the copy or move for a drop (on the UI thread) and returns it, if there is one.</summary>
    private Task? Drop(DragEventArgs e)
    {
        // Read what is dropped again: a source may name the real items only now that the mouse button is up
        // (7-Zip takes them out of the archive then; while dragging, it names only its temporary folder).
        _dragData = DropData.From(e.Data) ?? _dragData;
        UpdateDrop(e);
        var effect = e.Effect;
        var data = _dragData;
        var target = _dropTarget;
        EndDrop();
        // TuckIn carries out the operation itself, so the drag source must not delete anything.
        e.Effect = DragDropEffects.None;
        if (data == null || target == null || effect == DragDropEffects.None) return null;
        var args = new FilesDroppedEventArgs(data, target, DropRules.ToKind(effect));
        FilesDropped?.Invoke(this, args);
        return args.Operation;
    }

    private void EndDrop()
    {
        _dragData = null;
        _dropTarget = null;
        SetDropIndex(-1);
    }

    private void SetDropIndex(int index)
    {
        if (index == _dropIndex) return;
        _dropIndex = index;
        Invalidate();
    }

    private void UpdateDrop(DragEventArgs e)
    {
        var pt = PointToClient(new Point(e.X, e.Y));

        // Scroll sideways when hovering near the left or right edge.
        long now = Environment.TickCount64;
        int edge = _charWidth * 2;
        if (now - _lastAutoScroll > 300 && (pt.X < edge || pt.X > ClientSize.Width - edge))
        {
            SetFirstCol(_firstCol + (pt.X < edge ? -1 : 1));
            _lastAutoScroll = now;
        }

        if (_dragData == null || FolderPath == null)
        {
            e.Effect = DragDropEffects.None;
            SetDropIndex(-1);
            return;
        }

        int index = HitTest(pt);
        string target = FolderPath;
        int highlight = -1;
        if (index >= 0 && _items[index].IsDirectory && !_dragData.Contains(_items[index].FullPath))
        {
            target = _items[index].FullPath;
            highlight = index;
        }
        e.Effect = DropRules.Choose(e, _dragData, target);
        _dropTarget = target;
        SetDropIndex(e.Effect == DragDropEffects.None ? -1 : highlight);
    }

    // ---- keyboard ---------------------------------------------------------------------

    protected override bool IsInputKey(Keys keyData)
    {
        switch (keyData & Keys.KeyCode)
        {
            case Keys.Up:
            case Keys.Down:
            case Keys.Left:
            case Keys.Right:
            case Keys.Home:
            case Keys.End:
            case Keys.PageUp:
            case Keys.PageDown:
                return true;
        }
        return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        HideNameTip();
        if (e.Handled) return;

        if (e.KeyCode == Keys.Apps || (e.KeyCode == Keys.F10 && e.Shift))
        {
            // Context menu from the keyboard acts on the selection.
            ContextOnItem = SelectedItems.Count > 0;
            _contextFromKeyboard = true;
            return;
        }

        if (e.KeyCode == Keys.Back && !e.Control && !e.Alt)
        {
            NavigateUpRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = e.SuppressKeyPress = true;
            return;
        }

        int n = _items.Count;
        if (n == 0) return;
        int cur = Math.Max(0, _focus);
        int page = _rows * _visibleCols;
        int target;
        switch (e.KeyCode)
        {
            case Keys.Up: target = cur - 1; break;
            case Keys.Down: target = cur + 1; break;
            case Keys.Left: target = cur - _rows; break;
            case Keys.Right: target = cur + _rows; break;
            case Keys.Home: target = 0; break;
            case Keys.End: target = n - 1; break;
            case Keys.PageUp: target = cur - page; break;
            case Keys.PageDown: target = cur + page; break;
            case Keys.Space:
                if (_focus >= 0)
                {
                    _sel[_focus] = !_sel[_focus];
                    _anchor = _focus;
                    if (!e.Control && _focus < n - 1)
                    {
                        _focus++;
                        EnsureVisible(_focus);
                    }
                    Changed();
                }
                e.Handled = e.SuppressKeyPress = true;
                return;
            case Keys.Enter:
                if (FocusedItem is { } item && FocusedIsSelected) ItemActivated?.Invoke(this, item);
                e.Handled = e.SuppressKeyPress = true;
                return;
            default:
                return;
        }
        // With no focus, the first key goes to the first item (a folder just opened), or to where the focused
        // item was before it was deleted. Home and End go to the ends as always.
        if (_focus < 0 && e.KeyCode is not (Keys.Home or Keys.End)) target = Math.Max(0, _resume);
        MoveFocus(target, e.Shift, e.Control);
        e.Handled = true;
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        if (e.Handled || char.IsControl(e.KeyChar) || _items.Count == 0) return;

        long now = Environment.TickCount64;
        if (now - _typeAheadTick > 1000) _typeAhead = "";
        _typeAheadTick = now;
        _typeAhead += e.KeyChar;

        // A single letter steps to the next match; a longer prefix may stay on the current one.
        int start = _focus < 0 ? Math.Max(_resume, 0) : _typeAhead.Length == 1 ? _focus + 1 : _focus;
        for (int k = 0; k < _items.Count; k++)
        {
            int i = (start + k) % _items.Count;
            if (!_items[i].IsParent && _items[i].Name.StartsWith(_typeAhead, StringComparison.OrdinalIgnoreCase))
            {
                MoveFocus(i, false, false);
                break;
            }
        }
        e.Handled = true;
    }
}
