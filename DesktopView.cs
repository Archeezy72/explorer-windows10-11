using System.Runtime.InteropServices;
using static ExplorerPanel.Native;

namespace ExplorerPanel;

/// <summary>Читает и задаёт места значков рабочего стола через сам проводник.</summary>
internal static class DesktopView
{
    /// <summary>Места значков по полному имени; null, если стол недоступен; пусто, если Windows сама упорядочивает значки.</summary>
    public static Dictionary<string, POINT>? Read()
    {
        var result = new Dictionary<string, POINT>(StringComparer.OrdinalIgnoreCase);
        return Use(view =>
        {
            ForEach(view, (name, pidl) =>
            {
                if (view.GetItemPosition(pidl, out var p) == 0) result[name] = p;
            });
        }) ? result : null;
    }

    public static void Write(IReadOnlyDictionary<string, POINT> places)
    {
        Use(view => ForEach(view, (name, pidl) =>
        {
            if (!places.TryGetValue(name, out var want)) return;
            if (view.GetItemPosition(pidl, out var now) == 0 && now.X == want.X && now.Y == want.Y) return;
            view.SelectAndPositionItems(1, pidl, want, 0x80); // SVSI_POSITIONITEM: только место, без выделения
        }));
    }

    /// <summary>Размер клетки, в которой стоит один значок.</summary>
    public static POINT Spacing()
    {
        var result = new POINT { X = 76, Y = 91 };
        Use(view => { if (view.GetSpacing(out var p) == 0 && p.X > 0 && p.Y > 0) result = p; });
        return result;
    }

    private static void ForEach(IFolderView view, Action<string, IntPtr> action)
    {
        view.ItemCount(2, out int count); // SVGIO_ALLVIEW
        for (int i = 0; i < count; i++)
        {
            if (view.Item(i, out var pidl) != 0) continue;
            try
            {
                if (SHGetNameFromIDList(pidl, 0x80028000, out var text) != 0) continue;
                var name = Marshal.PtrToStringUni(text)!;
                Marshal.FreeCoTaskMem(text);
                action(name, pidl);
            }
            finally { Marshal.FreeCoTaskMem(pidl); }
        }
    }

    private static bool Use(Action<IFolderView> action)
    {
        try
        {
            dynamic windows = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"))!)!;
            object place = 0, root = Type.Missing;
            int hwnd = 0;
            object desktop = windows.FindWindowSW(ref place, ref root, 8, ref hwnd, 1); // SWC_DESKTOP, SWFO_NEEDDISPATCH
            var browserId = typeof(IShellBrowser).GUID;
            var service = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837"); // SID_STopLevelBrowser
            ((IServiceProvider)desktop).QueryService(service, browserId, out var browser);
            ((IShellBrowser)browser).QueryActiveShellView(out var shellView);
            var view = (IFolderView)shellView;
            if (view.GetAutoArrange() != 0) action(view);
            return true;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or NullReferenceException
            or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return false; }
    }

    [DllImport("shell32.dll")] private static extern int SHGetNameFromIDList(IntPtr pidl, uint form, out IntPtr name);

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        void QueryService(in Guid service, in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    }

    // Порядок методов повторяет shobjidl_core.h; ненужные обозначены заглушками.
    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        void _0(); void _1(); void _2(); void _3(); void _4(); void _5();
        void _6(); void _7(); void _8(); void _9(); void _10(); void _11();
        void QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)] out object view);
    }

    [ComImport, Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFolderView
    {
        void _0(); void _1(); void _2();
        [PreserveSig] int Item(int index, out IntPtr pidl);
        [PreserveSig] int ItemCount(uint flags, out int count);
        void _5(); void _6(); void _7();
        [PreserveSig] int GetItemPosition(IntPtr pidl, out POINT p);
        [PreserveSig] int GetSpacing(out POINT p);
        void _10();
        [PreserveSig] int GetAutoArrange();
        void _12();
        [PreserveSig] int SelectAndPositionItems(uint count, in IntPtr pidl, in POINT point, uint flags);
    }
}
