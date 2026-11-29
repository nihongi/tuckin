namespace TuckIn;

/// <summary>
/// Deletes the chosen Recycle Bin items permanently, oldest first, and shows how far it has got.
/// TuckIn deletes the files itself instead of handing the bin's paths to Windows' copy engine, which
/// treats them as Recycle Bin entries and counted something else than what was chosen. For each item
/// the data ($R) goes first and its record ($I) last, so a stop half way leaves that item in the
/// Recycle Bin (with what is left of it) and never leaves data that the Recycle Bin no longer shows.
/// </summary>
internal sealed class RecycleBinPurgeForm : Form
{
    private readonly IReadOnlyList<RecycledItem> _items;
    private readonly long _totalBytes;
    private readonly ProgressBar _bar;
    private readonly Label _status;
    private readonly Button _stop;
    private readonly System.Windows.Forms.Timer _timer;
    private volatile bool _stopRequested;
    private bool _running;
    private long _doneBytes;
    private int _doneItems;

    public RecycleBinPurgeForm(string drive, IReadOnlyList<RecycledItem> items)
    {
        _items = items;
        _totalBytes = Math.Max(1, items.Sum(i => i.Size));
        Text = T($"{drive} のごみ箱の整理", $"Organizing the Recycle Bin on {drive}");
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(460, 130);

        _status = new Label { AutoSize = false, Dock = DockStyle.Top, Height = 40 };
        _bar = new ProgressBar { Dock = DockStyle.Top, Height = 22, Maximum = 1000 };
        _stop = new Button { Text = T("中止", "Stop"), AutoSize = true, MinimumSize = new Size(88, 0) };
        _stop.Click += (_, _) => RequestStop();
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        buttons.Controls.Add(_stop);
        var root = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        root.Controls.Add(_bar);
        root.Controls.Add(_status);
        root.Controls.Add(buttons);
        Controls.Add(root);

        _timer = new System.Windows.Forms.Timer { Interval = 200 };
        _timer.Tick += (_, _) => ShowProgress();
        Shown += async (_, _) => await RunAsync();
    }

    /// <summary>Items deleted completely (data and record).</summary>
    public int DeletedItems => _doneItems;
    public long DeletedBytes { get; private set; }
    public bool Stopped { get; private set; }
    public List<string> Failed { get; } = new();

    private async Task RunAsync()
    {
        _running = true;
        _timer.Start();
        await Task.Run(Work);
        _timer.Stop();
        _running = false;
        ShowProgress();
        DialogResult = DialogResult.OK;
    }

    private void Work()
    {
        foreach (var item in _items)
        {
            if (_stopRequested)
            {
                Stopped = true;
                return;
            }
            try
            {
                if (Directory.Exists(item.DataPath)) DeleteFolder(item.DataPath);
                else if (File.Exists(item.DataPath)) DeleteFile(new FileInfo(item.DataPath));
                File.Delete(item.InfoPath);
                Interlocked.Increment(ref _doneItems);
                DeletedBytes += item.Size;
            }
            catch (OperationCanceledException)
            {
                Stopped = true;
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Failed.Add($"{item.OriginalPath}: {ex.Message}");
            }
        }
    }

    private void DeleteFolder(string folder)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false };
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", options).ToList())
        {
            if (_stopRequested) throw new OperationCanceledException();
            DeleteFile(file);
        }
        Directory.Delete(folder, recursive: true);
    }

    private void DeleteFile(FileInfo file)
    {
        long length = file.Length;
        if ((file.Attributes & FileAttributes.ReadOnly) != 0) file.Attributes &= ~FileAttributes.ReadOnly;
        file.Delete();
        Interlocked.Add(ref _doneBytes, length);
    }

    private void ShowProgress()
    {
        long done = Interlocked.Read(ref _doneBytes);
        _bar.Value = (int)Math.Min(1000, done * 1000 / _totalBytes);
        _status.Text = T($"完全に削除しています: {Fmt.Count(_doneItems)} / {Fmt.Count(_items.Count)} 個、{Fmt.ShortSize(done)} / {Fmt.ShortSize(_totalBytes)}",
                         $"Deleting permanently: {Fmt.Count(_doneItems)} of {Fmt.Count(_items.Count)} items, {Fmt.ShortSize(done)} of {Fmt.ShortSize(_totalBytes)}");
        if (_stopRequested && _running) _status.Text += T("（中止しています…）", " (stopping…)");
    }

    private void RequestStop()
    {
        _stopRequested = true;
        _stop.Enabled = false;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Closing the window stops after the file being deleted; it closes when the work has ended.
        if (_running)
        {
            e.Cancel = true;
            RequestStop();
        }
        base.OnFormClosing(e);
    }
}
