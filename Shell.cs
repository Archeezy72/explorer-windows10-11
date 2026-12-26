using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static ExplorerPanel.Native;

namespace ExplorerPanel;

internal static class Shell
{
    private const uint Icon = 0x100, DisplayName = 0x200, SmallIcon = 1, UseAttributes = 0x10;
    private static ImageSource? _folderIcon;
    /// <summary>На экранах с масштабом больше 100% мелкий значок выглядит мыльно.</summary>
    public static bool LargeIcons;

    public static ImageSource? FolderIcon => _folderIcon ??= GetIcon("folder", UseAttributes);

    public static ImageSource? GetIcon(string path, uint extra = 0)
    {
        var info = new SHFILEINFO();
        SHGetFileInfo(path, 0x10, ref info, Marshal.SizeOf<SHFILEINFO>(), Icon | extra | (LargeIcons ? 0 : SmallIcon));
        return ToImage(info);
    }

    private static ImageSource? ToImage(SHFILEINFO info)
    {
        if (info.hIcon == IntPtr.Zero) return null;
        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        finally { DestroyIcon(info.hIcon); }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ImageSource?> TypeIcons = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Значок файла: свой у программ и ярлыков, у остальных общий для типа.</summary>
    public static ImageSource? GetFileIcon(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.ToLowerInvariant() is ".exe" or ".lnk" or ".ico" or ".url"
            ? GetIcon(path)
            : TypeIcons.GetOrAdd(ext, e =>
            {
                var info = new SHFILEINFO();
                SHGetFileInfo("file" + e, 0x80, ref info, Marshal.SizeOf<SHFILEINFO>(), Icon | UseAttributes | (LargeIcons ? 0 : SmallIcon));
                return ToImage(info);
            });
    }

    public static string GetDisplayName(string path)
    {
        var info = new SHFILEINFO();
        SHGetFileInfo(path, 0, ref info, Marshal.SizeOf<SHFILEINFO>(), DisplayName);
        return string.IsNullOrEmpty(info.szDisplayName) ? path : info.szDisplayName;
    }

    public static IEnumerable<string> KnownFolders()
    {
        string[] ids =
        [
            "B4BFCC3A-DB2C-424C-B029-7FE99A87C641", // Рабочий стол
            "374DE290-123F-4565-9164-39C4925E467B", // Загрузки
            "FDD39AD0-238F-46AF-ADB4-6C85480369C7", // Документы
            "33E28130-4E1E-4676-835A-98395C3BC3BB", // Изображения
            "4BD8D571-6D19-48D3-BE97-422220080E43", // Музыка
            "18989B1D-99B5-455B-841C-AB7C74E4DDFC", // Видео
        ];
        foreach (var id in ids)
        {
            int hr = SHGetKnownFolderPath(new Guid(id), 0, IntPtr.Zero, out var p);
            var path = hr == 0 ? Marshal.PtrToStringUni(p) : null;
            Marshal.FreeCoTaskMem(p);
            if (path != null && Directory.Exists(path)) yield return path;
        }
    }

    /// <summary>Открывает папку в новом окне проводника; at — где должно появиться окно.</summary>
    public static async Task OpenFolder(string path, POINT? at)
    {
        var before = ExplorerWindows();
        // У корня диска кавычки нельзя: "C:\" читается как экранированная кавычка.
        var arg = path.EndsWith('\\') ? path : $"\"{path}\"";
        Process.Start(new ProcessStartInfo("explorer.exe", arg) { UseShellExecute = false })?.Dispose();
        if (at is not { } point) return;

        for (int i = 0; i < 250; i++)
        {
            await Task.Delay(20);
            var window = ExplorerWindows().Except(before).FirstOrDefault();
            if (window == IntPtr.Zero) continue;
            Place(window, point);
            // Проводник может сам вернуть окно на прошлое место, пока дорисовывается.
            await Task.Delay(200);
            Place(window, point);
            SetForegroundWindow(window);
            return;
        }
    }

    public static Task OpenFile(string path) => Task.Run(() =>
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) })?.Dispose());

    private static void Place(IntPtr window, POINT p)
    {
        if (IsZoomed(window)) ShowWindow(window, 1);
        GetWindowRect(window, out var r);
        var work = MonitorAt(p).rcWork;
        int w = Math.Min(r.Width, work.Width), h = Math.Min(r.Height, work.Height);
        int x = Math.Clamp(p.X - 60, work.Left, work.Right - w);
        int y = Math.Clamp(p.Y - 15, work.Top, work.Bottom - h);
        SetWindowPos(window, IntPtr.Zero, x, y, w, h, SWP_NOZORDER | SWP_NOACTIVATE);
    }

    private static HashSet<IntPtr> ExplorerWindows()
    {
        var result = new HashSet<IntPtr>();
        var name = new StringBuilder(64);
        EnumWindows((h, _) =>
        {
            if (IsWindowVisible(h) && GetClassName(h, name, 64) > 0 && name.ToString() == "CabinetWClass") result.Add(h);
            return true;
        }, IntPtr.Zero);
        return result;
    }
}
