using System.Runtime.InteropServices;

namespace TuckIn;

internal enum FileOpKind
{
    Copy,
    Move,
}

/// <summary>
/// Copy and move through Windows' own copy engine (IFileOperation), the same one Explorer uses:
/// progress dialog, name-conflict dialog, UAC prompts and cross-drive moves all come from Windows.
/// Each operation runs on its own STA thread so TuckIn stays responsive while it works.
/// </summary>
internal static class FileOperations
{
    private const uint FOF_RENAMEONCOLLISION = 0x0008;
    private const uint FOF_ALLOWUNDO = 0x0040;
    private const uint FOF_NOCONFIRMMKDIR = 0x0200;

    private const int COPYENGINE_E_USER_CANCELLED = unchecked((int)0x80270000);
    private const int HRESULT_ERROR_CANCELLED = unchecked((int)0x800704C7);

    /// <summary>Runs the operation. The result is false when the user cancelled or skipped something.</summary>
    public static Task<bool> RunAsync(FileOpKind kind, IReadOnlyList<string> sources, string destinationFolder, IntPtr owner)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                tcs.SetResult(Run(kind, sources, destinationFolder, owner));
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        })
        {
            // Not a background thread: closing TuckIn must not cut a copy off half way.
            IsBackground = false,
            Name = "TuckIn file operation",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    private static bool Run(FileOpKind kind, IReadOnlyList<string> sources, string destinationFolder, IntPtr owner)
    {
        var op = (IFileOperation)new FileOperationComObject();
        var items = new List<IShellItem>();
        try
        {
            uint flags = FOF_ALLOWUNDO | FOF_NOCONFIRMMKDIR;
            // Copying into the folder the items already live in makes "name - コピー" like Explorer does.
            if (kind == FileOpKind.Copy && sources.All(s => PathUtil.SamePath(Path.GetDirectoryName(s), destinationFolder)))
                flags |= FOF_RENAMEONCOLLISION;
            op.SetOperationFlags(flags);
            if (owner != IntPtr.Zero) op.SetOwnerWindow(owner);

            var destination = CreateItem(destinationFolder);
            items.Add(destination);
            foreach (var source in sources)
            {
                var item = CreateItem(source);
                items.Add(item);
                if (kind == FileOpKind.Copy) op.CopyItem(item, destination, null, IntPtr.Zero);
                else op.MoveItem(item, destination, null, IntPtr.Zero);
            }

            int hr = op.PerformOperations();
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
        uint Advise(IntPtr pfops);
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
