using System.Runtime.InteropServices;

namespace TuckIn;

/// <summary>
/// Items that are dragged or copied in Windows' own form ("Shell IDList Array") without file paths, such as
/// files inside a zip folder or on a phone. TuckIn keeps each item's ID list (PIDL) as bytes, so
/// the copy can run on another thread after the drag has ended, and hands them to Windows' copy
/// engine, which takes the files out of the zip just as Explorer does.
/// </summary>
internal sealed class ShellItemList
{
    /// <summary>The clipboard and drag format that holds the items.</summary>
    public const string Format = "Shell IDList Array";
    private const uint SFGAO_CANCOPY = 0x00000001;
    private const uint SIGDN_PARENTRELATIVEPARSING = 0x80018001;

    private ShellItemList(IReadOnlyList<byte[]> pidls, IReadOnlyList<string> names)
    {
        Pidls = pidls;
        Names = names;
    }

    /// <summary>Each item's absolute ID list.</summary>
    public IReadOnlyList<byte[]> Pidls { get; }

    /// <summary>Each item's name in its folder (such as "a.txt").</summary>
    public IReadOnlyList<string> Names { get; }

    public int Count => Pidls.Count;

    /// <summary>The items in <paramref name="data"/>, or null when there are none or some cannot be copied.</summary>
    public static ShellItemList? From(IDataObject data)
    {
        try
        {
            if (!data.GetDataPresent(Format) || data.GetData(Format) is not MemoryStream ms) return null;
            var pidls = ParseCida(ms.ToArray());
            if (pidls == null || pidls.Count == 0) return null;

            var names = new List<string>(pidls.Count);
            foreach (var pidl in pidls)
            {
                var item = CreateItem(pidl);
                try
                {
                    // Things that are not files (such as "This PC" or a Control Panel item) cannot be copied.
                    item.GetAttributes(SFGAO_CANCOPY, out uint attributes);
                    if ((attributes & SFGAO_CANCOPY) == 0) return null;
                    item.GetDisplayName(SIGDN_PARENTRELATIVEPARSING, out IntPtr name);
                    try
                    {
                        names.Add(Marshal.PtrToStringUni(name) ?? "");
                    }
                    finally
                    {
                        Marshal.FreeCoTaskMem(name);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(item);
                }
            }
            return new ShellItemList(pidls, names);
        }
        catch (Exception ex) when (ex is ExternalException or ArgumentException or InvalidCastException)
        {
            return null;
        }
    }

    /// <summary>Creates a shell item for one of <see cref="Pidls"/>. The caller releases it.</summary>
    public static T CreateItem<T>(byte[] pidl) where T : class
    {
        IntPtr p = Marshal.AllocCoTaskMem(pidl.Length);
        try
        {
            Marshal.Copy(pidl, 0, p, pidl.Length);
            var iid = typeof(T).GUID;
            SHCreateItemFromIDList(p, ref iid, out object item);
            return (T)item;
        }
        finally
        {
            Marshal.FreeCoTaskMem(p);
        }
    }

    private static IShellItem CreateItem(byte[] pidl) => CreateItem<IShellItem>(pidl);

    /// <summary>
    /// Reads a CIDA: a count, then offsets to the parent folder's ID list and to each item's ID
    /// list relative to it. Returns each item's absolute ID list (parent + item).
    /// </summary>
    private static List<byte[]>? ParseCida(byte[] cida)
    {
        if (cida.Length < 8) return null;
        int count = BitConverter.ToInt32(cida, 0);
        if (count <= 0 || 4 + (count + 1) * 4 > cida.Length) return null;

        int parentOffset = BitConverter.ToInt32(cida, 4);
        int parentLength = IdListLength(cida, parentOffset);
        if (parentLength < 0) return null;

        var result = new List<byte[]>(count);
        for (int i = 1; i <= count; i++)
        {
            int offset = BitConverter.ToInt32(cida, 4 + i * 4);
            int length = IdListLength(cida, offset);
            if (length < 0) return null;
            // parent without its 2-byte terminator, then the item with its terminator
            var pidl = new byte[parentLength + length + 2];
            Array.Copy(cida, parentOffset, pidl, 0, parentLength);
            Array.Copy(cida, offset, pidl, parentLength, length + 2);
            result.Add(pidl);
        }
        return result;
    }

    /// <summary>The length of the ID list at <paramref name="offset"/>, without its terminator; -1 if it runs past the end.</summary>
    private static int IdListLength(byte[] data, int offset)
    {
        if (offset < 0) return -1;
        int pos = offset;
        while (true)
        {
            if (pos + 2 > data.Length) return -1;
            int cb = BitConverter.ToUInt16(data, pos);
            if (cb == 0) return pos - offset;
            if (cb < 2) return -1;
            pos += cb;
        }
    }

    // ---- COM interop ---------------------------------------------------------------------

    [DllImport("shell32.dll", PreserveSig = false)]
    private static extern void SHCreateItemFromIDList(IntPtr pidl, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);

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
