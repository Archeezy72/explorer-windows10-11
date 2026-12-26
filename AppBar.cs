using System.Runtime.InteropServices;
using static ExplorerPanel.Native;

namespace ExplorerPanel;

/// <summary>Резервирует полосу у края экрана — тем же способом, что и панель задач.</summary>
internal sealed class AppBar(IntPtr hWnd)
{
    public static readonly uint Callback = RegisterWindowMessage("ExplorerPanel.AppBar.Callback");
    public const int PosChanged = 1, FullScreen = 2;
    private const uint New = 0, Remove = 1, QueryPos = 2, SetPos = 3, Activate = 6, WindowPosChanged = 9;
    private bool _registered;
    public bool IsReserved => _registered;

    private APPBARDATA Data() => new() { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = hWnd, uCallbackMessage = Callback };

    /// <summary>Занимает полосу и возвращает прямоугольник, который выделила система.</summary>
    public RECT Reserve(RECT monitor, bool left, int width)
    {
        var d = Data();
        if (!_registered)
        {
            SHAppBarMessage(New, ref d);
            _registered = true;
        }
        d.uEdge = left ? 0u : 2u;
        d.rc = monitor;
        SetWidth();
        SHAppBarMessage(QueryPos, ref d);
        SetWidth();
        SHAppBarMessage(SetPos, ref d);
        return d.rc;

        void SetWidth()
        {
            if (left) d.rc.Right = d.rc.Left + width;
            else d.rc.Left = d.rc.Right - width;
        }
    }

    public void Release()
    {
        if (!_registered) return;
        var d = Data();
        SHAppBarMessage(Remove, ref d);
        _registered = false;
    }

    /// <summary>Проводник перезапустился и забыл о нас.</summary>
    public void Forget() => _registered = false;

    public void NotifyActivate() => Notify(Activate);
    public void NotifyMoved() => Notify(WindowPosChanged);

    private void Notify(uint msg)
    {
        if (!_registered) return;
        var d = Data();
        SHAppBarMessage(msg, ref d);
    }
}
