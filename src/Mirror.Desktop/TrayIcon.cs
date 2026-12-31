using System.Runtime.InteropServices;

namespace Mirror.Desktop;

/// <summary>通知領域への登録に成功した間だけ最小化を収納に切り替える。</summary>
internal sealed class TrayIcon : IDisposable
{
    private const uint Callback = 0x8000 + 517;
    private const uint Add = 0, Delete = 2;
    private const uint WmSize = 5, Minimized = 1, LeftUp = 0x202, RightUp = 0x205;
    internal delegate bool Notify(uint operation, ref IconData data);
    private readonly Notify _notify;
    private readonly nint _window;
    private readonly Action<Action> _enqueue;
    private readonly Action _exit;
    private readonly WindowProc _proc;
    private readonly uint _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
    private bool _installed, _hidden;
    private IconData _data;

    internal TrayIcon(nint window, Action<Action> enqueue, Action exit, nint icon, Notify? notify = null)
    {
        _notify = notify ?? Shell_NotifyIconW;
        _window = window;
        _enqueue = enqueue;
        _exit = exit;
        _proc = ProcessMessage;
        _data = new IconData
        {
            Size = (uint)Marshal.SizeOf<IconData>(), Window = window, Id = 1,
            Flags = 1 | 2 | 4, Message = Callback, Tip = "Mirror — クリックで表示",
            Icon = icon
        };
    }

    internal bool Enable()
    {
        if (_installed) return true;
        if (_data.Icon == 0 || _taskbarCreated == 0 || !SetWindowSubclass(_window, _proc, Callback, 0)) return false;
        if (_notify(Add, ref _data)) return _installed = true;
        RemoveWindowSubclass(_window, _proc, Callback);
        return false;
    }

    internal bool HideOnMinimize { get; set; } = true;

    internal bool Hide()
    {
        if (!_installed) return false;
        _hidden = true;
        ShowWindow(_window, 0);
        return true;
    }

    internal void Restore()
    {
        if (!_hidden && !IsIconic(_window)) return;
        _hidden = false;
        ShowWindow(_window, 9); // SW_RESTORE
        SetForegroundWindow(_window);
    }

    private nint ProcessMessage(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        // WinUI のウィンドウ処理が終わってから UI スレッドで操作する。
        if (_installed && HideOnMinimize && message == WmSize && wParam == Minimized)
        {
            _enqueue(() =>
            {
                if (HideOnMinimize && IsIconic(_window)) Hide();
            });
        }
        else if (_installed && message == _taskbarCreated)
        {
            _enqueue(() =>
            {
                if (_installed && !_notify(Add, ref _data))
                {
                    Restore();
                    Dispose();
                }
            });
        }
        else if (_installed && message == Callback && wParam == _data.Id)
        {
            if ((uint)lParam == LeftUp) _enqueue(Show);
            if ((uint)lParam == RightUp) _enqueue(Menu);
            return 0;
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private void Show()
    {
        if (!_installed) return;
        Restore();
        SetForegroundWindow(_window);
    }

    private void Menu()
    {
        if (!_installed || !GetCursorPos(out var point)) return;
        var menu = CreatePopupMenu();
        if (menu == 0) return;
        try
        {
            AppendMenuW(menu, 0, 1, "Mirror を表示");
            AppendMenuW(menu, 0, 2, "受信を停止して終了");
            SetForegroundWindow(_window);
            // TPM_RETURNCMD | TPM_RIGHTBUTTON
            int command = TrackPopupMenu(menu, 0x102, point.X, point.Y, 0, _window, 0);
            PostMessageW(_window, 0, 0, 0);
            if (command == 1) Show();
            if (command == 2 && _installed) _exit();
        }
        finally { DestroyMenu(menu); }
    }

    public void Dispose()
    {
        if (!_installed) return;
        _installed = false;
        _notify(Delete, ref _data);
        RemoveWindowSubclass(_window, _proc, Callback);
    }

    // NOTIFYICONDATAW（Windows x64）。アイコンの所有者は WindowIcons。
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct IconData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Message;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string? Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string? InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    private delegate nint WindowProc(nint hwnd, uint msg, nuint w, nint l, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint hwnd, WindowProc proc, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint hwnd, WindowProc proc, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint hwnd, uint msg, nuint w, nint l);
    [DllImport("shell32.dll")] private static extern bool Shell_NotifyIconW(uint op, ref IconData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out System.Drawing.Point point);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern bool AppendMenuW(nint menu, uint flags, nuint id, string text);
    [DllImport("user32.dll")] private static extern int TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint hwnd, nint rect);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint hwnd, uint message, nuint w, nint l);
}
