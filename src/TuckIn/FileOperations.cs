using System.Runtime.InteropServices;

namespace TuckIn;

internal enum FileOpKind
{
    Copy,
    Move,
}

/// <summary>
/// Copy, move, delete and rename through Windows' own copy engine (IFileOperation), the same one
/// Explorer uses: progress, confirmation, name-conflict and UAC dialogs all come from Windows, and
/// deleting goes to the Recycle Bin. Each operation runs on its own STA thread so TuckIn stays
/// responsive while it works.
/// </summary>
internal static class FileOperations
{
    private const uint FOF_SILENT = 0x0004;
    private const uint FOF_RENAMEONCOLLISION = 0x0008;
    private const uint FOF_ALLOWUNDO = 0x0040;
    private const uint FOF_NOCONFIRMMKDIR = 0x0200;
    private const uint FOF_WANTNUKEWARNING = 0x4000;
    private const uint FOFX_RECYCLEONDELETE = 0x00080000;

    private const int COPYENGINE_E_USER_CANCELLED = unchecked((int)0x80270000);
    private const int HRESULT_ERROR_CANCELLED = unchecked((int)0x800704C7);

    /// <summary>Copies or moves. The result is false when the user cancelled or skipped something.</summary>
    public static Task<bool> RunAsync(FileOpKind kind, IReadOnlyList<string> sources, string destinationFolder, IntPtr owner,
        RunningOperation? progress = null)
    {
        uint flags = FOF_ALLOWUNDO | FOF_NOCONFIRMMKDIR;
        // Copying into the folder the items already live in makes "name - コピー" like Explorer does.
        if (kind == FileOpKind.Copy && sources.All(s => PathUtil.SamePath(Path.GetDirectoryName(s), destinationFolder)))
            flags |= FOF_RENAMEONCOLLISION;

        return RunOnStaThread(() => Execute(flags, owner, progress, (op, keep) =>
        {
            var destination = keep(CreateItem(destinationFolder));
            foreach (var source in sources)
            {
                var item = keep(CreateItem(source));
                if (kind == FileOpKind.Copy) op.CopyItem(item, destination, null, IntPtr.Zero);
                else op.MoveItem(item, destination, null, IntPtr.Zero);
            }
        }));
    }

    /// <summary>Copies items that have no file path, such as files inside a zip folder.</summary>
    public static Task<bool> CopyShellItemsAsync(ShellItemList items, string destinationFolder, IntPtr owner,
        RunningOperation? progress = null) =>
        RunOnStaThread(() => Execute(FOF_ALLOWUNDO | FOF_NOCONFIRMMKDIR, owner, progress, (op, keep) =>
        {
            var destination = keep(CreateItem(destinationFolder));
            foreach (var pidl in items.Pidls)
                op.CopyItem(keep(ShellItemList.CreateItem<IShellItem>(pidl)), destination, null, IntPtr.Zero);
        }));

    /// <summary>
    /// Deletes to the Recycle Bin, or permanently when <paramref name="permanent"/> is true.
    /// Windows asks for confirmation as it does in Explorer, and warns when something cannot
    /// go to the Recycle Bin.
    /// </summary>
    public static Task<bool> DeleteAsync(IReadOnlyList<string> paths, bool permanent, IntPtr owner, RunningOperation? progress = null)
    {
        uint flags = permanent ? 0 : FOF_ALLOWUNDO | FOFX_RECYCLEONDELETE | FOF_WANTNUKEWARNING;
        return RunOnStaThread(() => Execute(flags, owner, progress, (op, keep) =>
        {
            foreach (var path in paths) op.DeleteItem(keep(CreateItem(path)), IntPtr.Zero);
        }));
    }

    /// <summary>Renames without a progress dialog (as Explorer does); conflicts and errors still get Windows' dialogs.</summary>
    public static Task<bool> RenameAsync(string path, string newName, IntPtr owner) =>
        RunOnStaThread(() => Execute(FOF_ALLOWUNDO | FOF_SILENT, owner, null, (op, keep) =>
            op.RenameItem(keep(CreateItem(path)), newName, IntPtr.Zero)));

    /// <summary>
    /// True when <paramref name="newName"/> differs from <paramref name="oldName"/> only in spaces at the start or
    /// the end (and perhaps in letter case), as when a leading space is removed. Windows' copy engine, and so
    /// File Explorer, takes such names to be the same and refuses ("the source and destination file names are
    /// the same"), though the file system allows the rename.
    /// </summary>
    public static bool DiffersOnlyInOuterSpaces(string oldName, string newName) =>
        !string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase) && // a change of case alone works there
        string.Equals(oldName.Trim(' '), newName.Trim(' '), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Renames with the file system itself, for the names <see cref="DiffersOnlyInOuterSpaces"/> describes.
    /// Nothing is replaced: if another item already has the new name, this fails. Edit → Undo in File Explorer
    /// does not know about it.
    /// </summary>
    public static Task RenameDirectlyAsync(string path, string newName) => Task.Run(() =>
    {
        string target = Path.Combine(Path.GetDirectoryName(path) ?? "", newName);
        if (!MoveFileEx(PathUtil.ForIo(path), PathUtil.ForIo(target), 0))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    });

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool MoveFileEx(string existingName, string newName, uint flags);

    private static Task<bool> RunOnStaThread(Func<bool> work)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                tcs.SetResult(work());
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        })
        {
            // Not a background thread: closing TuckIn must not cut an operation off half way.
            IsBackground = false,
            Name = "TuckIn file operation",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    /// <summary>
    /// Creates an IFileOperation, lets <paramref name="queue"/> add work, and performs it.
    /// With <paramref name="progress"/>, Windows reports its progress there while it works.
    /// </summary>
    private static bool Execute(uint flags, IntPtr owner, RunningOperation? progress,
        Action<IFileOperation, Func<IShellItem, IShellItem>> queue)
    {
        var op = (IFileOperation)new FileOperationComObject();
        var items = new List<IShellItem>();
        uint cookie = 0;
        try
        {
            op.SetOperationFlags(flags);
            if (owner != IntPtr.Zero) op.SetOwnerWindow(owner);
            if (progress != null)
            {
                // Windows opens its progress and confirmation windows on this thread.
                progress.OsThreadId = OperationWindows.GetCurrentThreadId();
                cookie = op.Advise(new ProgressSink(progress));
            }
            queue(op, item =>
            {
                items.Add(item);
                return item;
            });

            int hr = op.PerformOperations();
            if (cookie != 0) op.Unadvise(cookie);
            if (hr == COPYENGINE_E_USER_CANCELLED || hr == HRESULT_ERROR_CANCELLED) return false;
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
            return !op.GetAnyOperationsAborted();
        }
        finally
        {
            foreach (var item in items) Marshal.ReleaseComObject(item);
            Marshal.ReleaseComObject(op);
        }
    }

    private static IShellItem CreateItem(string path)
    {
        var iid = typeof(IShellItem).GUID;
        SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var item);
        return item;
    }

    // ---- COM interop ---------------------------------------------------------------------

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath, IntPtr pbc, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem ppv);

    [ComImport]
    [Guid("3ad05575-8857-4850-9277-11b85bdb8e09")]
    private class FileOperationComObject
    {
    }

    [ComImport]
    [Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        uint Advise(IFileOperationProgressSink pfops);
        void Unadvise(uint dwCookie);
        void SetOperationFlags(uint dwOperationFlags);
        void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string pszMessage);
        void SetProgressDialog(IntPtr popd);
        void SetProperties(IntPtr pproparray);
        void SetOwnerWindow(IntPtr hwndOwner);
        void ApplyPropertiesToItem(IShellItem psiItem);
        void ApplyPropertiesToItems(IntPtr punkItems);
        void RenameItem(IShellItem psiItem, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, IntPtr pfopsItem);
        void RenameItems(IntPtr pUnkItems, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);
        void MoveItem(IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName, IntPtr pfopsItem);
        void MoveItems(IntPtr punkItems, IShellItem psiDestinationFolder);
        void CopyItem(IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszCopyName, IntPtr pfopsItem);
        void CopyItems(IntPtr punkItems, IShellItem psiDestinationFolder);
        void DeleteItem(IShellItem psiItem, IntPtr pfopsItem);
        void DeleteItems(IntPtr punkItems);
        void NewItem(IShellItem psiDestinationFolder, uint dwFileAttributes, [MarshalAs(UnmanagedType.LPWStr)] string pszName,
            [MarshalAs(UnmanagedType.LPWStr)] string? pszTemplateName, IntPtr pfopsItem);
        [PreserveSig]
        int PerformOperations();
        [return: MarshalAs(UnmanagedType.Bool)]
        bool GetAnyOperationsAborted();
    }

    [ComImport]
    [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(uint sigdnName, out IntPtr ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem psi, uint hint, out int piOrder);
    }
}
