using System.Runtime.InteropServices;

namespace ExplorerPanel;

internal enum TransferResult { Done, Cancelled, Failed }

/// <summary>Копирует и переносит файлы средствами Windows: с окном прогресса, вопросами о совпадениях и отменой по Ctrl+Z.</summary>
internal static class FileTransfer
{
    private const uint AllowUndo = 0x40, NoConfirmMkDir = 0x200, RenameOnCollision = 0x8, AddUndoRecord = 0x20000000;

    public static string? ParentOf(string path) => Path.GetDirectoryName(path.TrimEnd('\\'));

    public static bool Same(string? a, string? b) =>
        string.Equals(a?.TrimEnd('\\'), b?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>Почему сюда нельзя, либо null, если можно.</summary>
    public static string? Refusal(IReadOnlyList<string> files, string target, bool move)
    {
        foreach (var f in files)
        {
            if (Same(f, target) || target.StartsWith(f.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                return Texts.IntoItself;
        }
        return move && files.All(f => Same(ParentOf(f), target)) ? Texts.AlreadyHere : null;
    }

    public static Task<TransferResult> RunAsync(IReadOnlyList<string> files, string target, bool move)
    {
        var done = new TaskCompletionSource<TransferResult>();
        // Диалогам Windows нужен STA-поток, а панель не должна замирать на время копирования.
        var thread = new Thread(() =>
        {
            try { done.SetResult(Run(files, target, move)); }
            catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                done.SetResult(TransferResult.Failed);
            }
            catch (Exception e) { done.SetException(e); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); // не фоновый: закрытие панели не должно обрывать перенос
        return done.Task;
    }

    private static TransferResult Run(IReadOnlyList<string> files, string target, bool move)
    {
        var op = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3AD05575-8857-4850-9277-11B85BDB8E09"))!)!;
        try
        {
            uint flags = AllowUndo | AddUndoRecord | NoConfirmMkDir;
            // Копия в ту же папку получает имя «… — копия», как в проводнике.
            if (!move && files.All(f => Same(ParentOf(f), target))) flags |= RenameOnCollision;
            op.SetOperationFlags(flags);
            var folder = Item(target);
            foreach (var f in files)
            {
                if (move && Same(ParentOf(f), target)) continue;
                if (move) op.MoveItem(Item(f), folder, null, IntPtr.Zero);
                else op.CopyItem(Item(f), folder, null, IntPtr.Zero);
            }
            int hr = op.PerformOperations();
            op.GetAnyOperationsAborted(out bool aborted);
            if (aborted || hr == unchecked((int)0x800704C7) || hr == unchecked((int)0x80270000)) return TransferResult.Cancelled;
            return hr >= 0 ? TransferResult.Done : TransferResult.Failed;
        }
        finally { Marshal.FinalReleaseComObject(op); }
    }

    private static IShellItem Item(string path)
    {
        SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItem).GUID, out var item);
        return item;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr bindContext, in Guid iid, out IShellItem item);

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem { }

    // Порядок методов повторяет shobjidl_core.h, менять его нельзя.
    [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        uint Advise(IntPtr sink);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
        void SetProgressDialog(IntPtr dialog);
        void SetProperties(IntPtr properties);
        void SetOwnerWindow(IntPtr owner);
        void ApplyPropertiesToItem(IShellItem item);
        void ApplyPropertiesToItems([MarshalAs(UnmanagedType.IUnknown)] object items);
        void RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr sink);
        void RenameItems([MarshalAs(UnmanagedType.IUnknown)] object items, [MarshalAs(UnmanagedType.LPWStr)] string name);
        void MoveItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name, IntPtr sink);
        void MoveItems([MarshalAs(UnmanagedType.IUnknown)] object items, IShellItem folder);
        void CopyItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name, IntPtr sink);
        void CopyItems([MarshalAs(UnmanagedType.IUnknown)] object items, IShellItem folder);
        void DeleteItem(IShellItem item, IntPtr sink);
        void DeleteItems([MarshalAs(UnmanagedType.IUnknown)] object items);
        void NewItem(IShellItem folder, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name,
            [MarshalAs(UnmanagedType.LPWStr)] string? template, IntPtr sink);
        [PreserveSig] int PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }
}
