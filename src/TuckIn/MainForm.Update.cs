using System.Diagnostics;
using System.Globalization;

namespace TuckIn;

/// <summary>Checking for updates and updating from GitHub (not in the Microsoft Store version).</summary>
internal sealed partial class MainForm
{
    private const string UpdateTempPrefix = "TuckIn-update-";

    private bool _updateChecking;
    private CancellationTokenSource? _updateDownload;
    private ToolStripStatusLabel? _updateText;
    private ToolStripProgressBar? _updateBar;
    private ToolStripStatusLabel? _updateCancel;

    /// <summary>Started once TuckIn has closed (and saved its windows): the installer, a new portable exe, or TuckIn again.</summary>
    private ProcessStartInfo? _runAfterClose;

    private ToolStripItem[] CreateUpdateMenuItems()
    {
        if (!Distribution.ChecksForUpdates) return Array.Empty<ToolStripItem>();
        var check = Item(T("更新を確認(&U)...", "Check for &Updates..."), Keys.None, (_, _) => CheckForUpdates(manual: true));
        var atStart = new ToolStripMenuItem(T("起動時に更新を確認する(&S)", "Check for Updates at &Startup"))
        {
            Checked = _settings.CheckUpdatesAtStart,
            CheckOnClick = true,
        };
        atStart.CheckedChanged += (_, _) =>
        {
            _settings.CheckUpdatesAtStart = atStart.Checked;
            SaveSettings();
        };
        return new ToolStripItem[] { check, atStart, new ToolStripSeparator() };
    }

    private void AddUpdateStatusItems(StatusStrip strip)
    {
        _updateText = new ToolStripStatusLabel { Visible = false };
        _updateBar = new ToolStripProgressBar { Visible = false, Maximum = 1000, Size = new Size(LogicalToDeviceUnits(120), LogicalToDeviceUnits(14)) };
        _updateCancel = new ToolStripStatusLabel(T("中止", "Cancel")) { Visible = false, IsLink = true };
        _updateCancel.Click += (_, _) => _updateDownload?.Cancel();
        strip.Items.AddRange(new ToolStripItem[] { _updateText, _updateBar, _updateCancel });
    }

    /// <summary>A few seconds after starting, so the check does not slow down the start.</summary>
    private void StartUpdateCheckAtStartup()
    {
        CleanUpUpdateFiles();
        if (!Distribution.ChecksForUpdates || !_settings.CheckUpdatesAtStart) return;
        var timer = new System.Windows.Forms.Timer { Interval = 5000 };
        timer.Tick += (_, _) =>
        {
            timer.Dispose();
            CheckForUpdates(manual: false);
        };
        timer.Start();
    }

    /// <summary>At startup only a newer version is told about; checking from the menu always answers.</summary>
    private async void CheckForUpdates(bool manual)
    {
        if (_updateChecking) return;
        if (_updateDownload != null)
        {
            if (manual) _messageLabel.Text = T("新しい版をダウンロードしています", "The new version is being downloaded");
            return;
        }
        _updateChecking = true;
        UpdateResult result;
        try
        {
            if (manual) _messageLabel.Text = T("更新を確認しています…", "Checking for updates…");
            result = await UpdateCheck.CheckAsync(CancellationToken.None);
        }
        finally
        {
            _updateChecking = false;
        }
        if (IsDisposed) return;
        if (manual) _messageLabel.Text = "";

        switch (result.Status)
        {
            case UpdateStatus.Newer:
                if (!manual && result.Latest == _settings.SkipVersion) return;
                OfferUpdate(result, manual);
                break;
            case UpdateStatus.Latest when manual:
                TaskDialog.ShowDialog(this, new TaskDialogPage
                {
                    Caption = "TuckIn",
                    Heading = T("最新の版です", "TuckIn is up to date"),
                    Text = T($"TuckIn {result.Current} は最新の版です。", $"TuckIn {result.Current} is the latest version."),
                    Icon = TaskDialogIcon.Information,
                });
                break;
            case UpdateStatus.Error when manual:
                ShowUpdateProblem(T("更新を確認できませんでした", "Could not check for updates"), UpdateCheck.Describe(result));
                break;
        }
    }

    private void ShowUpdateProblem(string heading, string text)
    {
        var page = new TaskDialogButton(T("ダウンロードページを開く", "Open Download Page"));
        var dialog = new TaskDialogPage
        {
            Caption = "TuckIn",
            Heading = heading,
            Text = text,
            Icon = TaskDialogIcon.Warning,
            AllowCancel = true,
            Buttons = { page, TaskDialogButton.Close },
            DefaultButton = TaskDialogButton.Close,
        };
        if (TaskDialog.ShowDialog(this, dialog) == page) Shell.OpenUrl(UpdateCheck.LatestPage);
    }

    private void OfferUpdate(UpdateResult r, bool manual)
    {
        bool portable = Distribution.Kind == DistributionKind.Portable;
        var file = portable ? r.Portable : Distribution.Kind == DistributionKind.Installer ? r.Installer : null;
        string text = T($"いまの版は {r.Current} です。", $"You have version {r.Current}.");
        if (file != null && portable)
            text += T($"「ダウンロード」を選ぶと、新しい版の {file.Name} を、この TuckIn と同じフォルダに保存します。",
                $" Download saves the new version, {file.Name}, in the same folder as this TuckIn.");
        else if (file != null)
            text += T("「ダウンロードして更新」を選ぶと、新しい版をダウンロードしてから更新します。",
                " Download and Update downloads the new version and then updates TuckIn.");

        var download = new TaskDialogButton(portable ? T("ダウンロード", "Download") : T("ダウンロードして更新", "Download and Update"));
        var page = new TaskDialogButton(T("ダウンロードページを開く", "Open Download Page"));
        var later = new TaskDialogButton(T("後で", "Later"));
        var dialog = new TaskDialogPage
        {
            Caption = "TuckIn",
            Heading = T($"新しい版 {r.Latest} があります", $"TuckIn {r.Latest} is available"),
            Text = text,
            Icon = TaskDialogIcon.Information,
            AllowCancel = true,
            Verification = manual ? null : new TaskDialogVerificationCheckBox(T($"{r.Latest} のことは今後知らせない", $"Don't remind me about {r.Latest}")),
        };
        if (file != null) dialog.Buttons.Add(download);
        dialog.Buttons.Add(page);
        dialog.Buttons.Add(later);
        dialog.DefaultButton = file != null ? download : page;

        var chosen = TaskDialog.ShowDialog(this, dialog);
        if (dialog.Verification is { Checked: true })
        {
            _settings.SkipVersion = r.Latest;
            SaveSettings();
        }
        if (chosen == download && file != null) StartDownload(r.Latest!, file);
        else if (chosen == page) Shell.OpenUrl(UpdateCheck.LatestPage);
    }

    private static string Megabytes(long bytes) => (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture);

    private void ShowDownload(string version, long got, long total)
    {
        // Progress reports arrive through the message queue and can come after the download has ended.
        if (_updateText == null || _updateBar == null || _updateCancel == null || _updateDownload == null) return;
        _updateText.Text = T($"{version} をダウンロード中… {Megabytes(got)} / {Megabytes(total)} MB",
            $"Downloading {version}… {Megabytes(got)} / {Megabytes(total)} MB");
        _updateBar.Value = total > 0 ? (int)Math.Clamp(got * 1000 / total, 0, 1000) : 0;
        _updateText.Visible = _updateBar.Visible = _updateCancel.Visible = true;
    }

    private void HideDownload()
    {
        if (_updateText == null || _updateBar == null || _updateCancel == null) return;
        _updateText.Visible = _updateBar.Visible = _updateCancel.Visible = false;
    }

    private async void StartDownload(string version, ReleaseFile file)
    {
        bool portable = Distribution.Kind == DistributionKind.Portable;
        string? tempDir = null;
        string target;
        try
        {
            if (portable)
            {
                target = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, file.Name);
            }
            else
            {
                tempDir = Path.Combine(Path.GetTempPath(), UpdateTempPrefix + Guid.NewGuid().ToString("N")[..8]);
                Directory.CreateDirectory(tempDir);
                target = Path.Combine(tempDir, file.Name);
            }
        }
        catch (Exception ex)
        {
            ShowUpdateProblem(T("更新をダウンロードできませんでした", "The update could not be downloaded"), ex.Message);
            return;
        }

        var cancel = new CancellationTokenSource();
        _updateDownload = cancel;
        ShowDownload(version, 0, file.Size);
        try
        {
            await UpdateCheck.DownloadAsync(file, target, new Progress<long>(got => ShowDownload(version, got, file.Size)), cancel.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or UpdateDownloadException)
        {
            HideDownload();
            DeleteQuietly(tempDir);
            if (IsDisposed) return;
            if (ex is OperationCanceledException) _messageLabel.Text = T("ダウンロードを中止しました", "Download canceled");
            else ShowUpdateProblem(T("更新をダウンロードできませんでした", "The update could not be downloaded"), ex.Message);
            return;
        }
        finally
        {
            _updateDownload = null;
            cancel.Dispose();
        }
        HideDownload();
        if (IsDisposed) return;

        if (portable) OfferNewPortable(version, target);
        else await OfferInstall(version, target);
    }

    private void OfferNewPortable(string version, string exe)
    {
        var start = new TaskDialogButton(T("新しい版を起動", "Start the New Version"));
        var later = new TaskDialogButton(T("後で", "Later"));
        var dialog = new TaskDialogPage
        {
            Caption = "TuckIn",
            Heading = T($"{version} をダウンロードしました", $"TuckIn {version} has been downloaded"),
            Text = T($"この TuckIn と同じフォルダに {Path.GetFileName(exe)} を保存しました。新しい版を起動すると、この TuckIn は閉じます。設定と開いているウィンドウは、新しい版に引き継がれます。古い exe は、あとで削除してかまいません。",
                $"{Path.GetFileName(exe)} has been saved in the same folder as this TuckIn. Starting the new version closes this one; the new version keeps your settings and open windows. You can delete the old exe afterwards."),
            Icon = TaskDialogIcon.Information,
            AllowCancel = true,
            Buttons = { start, later },
            DefaultButton = start,
        };
        if (TaskDialog.ShowDialog(this, dialog) != start) return;
        _runAfterClose = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var arg in _restartArgs) _runAfterClose.ArgumentList.Add(arg);
        Close();
    }

    private async Task OfferInstall(string version, string installer)
    {
        var now = new TaskDialogButton(T("いま更新する", "Update Now"));
        var atClose = new TaskDialogButton(T("TuckIn を閉じるときに更新する", "Update When TuckIn Closes"));
        var dialog = new TaskDialogPage
        {
            Caption = "TuckIn",
            Heading = T($"{version} に更新する準備ができました", $"Ready to update to TuckIn {version}"),
            Text = T("「いま更新する」を選ぶと、TuckIn を閉じて更新し、起動し直します。開いているウィンドウは元に戻ります。",
                "Update Now closes TuckIn, updates it and starts it again, with the same windows open."),
            Icon = TaskDialogIcon.Information,
            Buttons = { now, atClose },
            DefaultButton = now,
        };
        bool relaunch = TaskDialog.ShowDialog(this, dialog) == now;
        _runAfterClose = InstallerStartInfo(installer, relaunch);
        if (!relaunch)
        {
            _messageLabel.Text = T($"TuckIn を閉じると {version} に更新します", $"TuckIn will be updated to {version} when it closes");
            return;
        }

        // Closing in the middle of a copy, move or delete would stop it.
        if (_operations.Any(o => o.IsActive))
        {
            _messageLabel.Text = T("コピー・移動・削除が終わったら、TuckIn を閉じて更新します", "TuckIn will close and update when the copy, move or delete has finished");
            while (_operations.Any(o => o.IsActive))
            {
                await Task.Delay(1000);
                if (IsDisposed) return;
            }
        }
        Close();
    }

    /// <summary>
    /// Runs the installer without its wizard, into the same place: TuckIn installed under Program Files
    /// is updated for all users (Windows asks for permission), otherwise for this user only.
    /// </summary>
    private static ProcessStartInfo InstallerStartInfo(string installer, bool relaunch)
    {
        string exe = Environment.ProcessPath ?? "";
        bool allUsers = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
            .Select(Environment.GetFolderPath)
            .Any(dir => dir.Length > 0 && PathUtil.IsSameOrUnder(exe, dir));
        var info = new ProcessStartInfo(installer) { UseShellExecute = true };
        string args = "/SILENT /SUPPRESSMSGBOXES /NORESTART " + (allUsers ? "/ALLUSERS" : "/CURRENTUSER");
        if (relaunch) args += " /RELAUNCH=1";
        info.Arguments = args;
        return info;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        _updateDownload?.Cancel();
        if (_runAfterClose == null) return;
        try
        {
            // TuckIn is still the foreground app; let the program it starts come to the front.
            AllowSetForegroundWindow(ASFW_ANY);
            Process.Start(_runAfterClose)?.Dispose();
        }
        catch (Exception ex)
        {
            MessageBox.Show(T($"起動できませんでした。\n{_runAfterClose.FileName}\n\n{ex.Message}",
                $"Could not start:\n{_runAfterClose.FileName}\n\n{ex.Message}"), "TuckIn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private const int ASFW_ANY = -1;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>Starts TuckIn again after it has closed (to switch the language).</summary>
    private void Restart()
    {
        if (Environment.ProcessPath is not { } exe) return;
        _runAfterClose = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var arg in _restartArgs) _runAfterClose.ArgumentList.Add(arg);
        Close();
    }

    /// <summary>Removes installers left from earlier updates, and unfinished portable downloads.</summary>
    private static void CleanUpUpdateFiles()
    {
        try
        {
            foreach (var dir in new DirectoryInfo(Path.GetTempPath()).EnumerateDirectories(UpdateTempPrefix + "*"))
            {
                if (DateTime.Now - dir.CreationTime > TimeSpan.FromMinutes(1)) DeleteQuietly(dir.FullName);
            }
            if (Distribution.Kind == DistributionKind.Portable && Path.GetDirectoryName(Environment.ProcessPath) is { } exeDir)
            {
                foreach (var part in Directory.EnumerateFiles(exeDir, "TuckIn-*-portable.exe.part")) File.Delete(part);
            }
        }
        catch (Exception)
        {
            // Tried again at the next start.
        }
    }

    private static void DeleteQuietly(string? dir)
    {
        if (dir == null) return;
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (Exception)
        {
            // In use (the installer may still be running); removed at a later start.
        }
    }
}
