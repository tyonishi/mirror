using System.Runtime.InteropServices;
using Mirror.Desktop;

internal static class TraySelfTest
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CreateWindowExW(uint ex, string cls, string title, uint style, int x, int y,
        int width, int height, nint parent, nint menu, nint module, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern nint SendMessageW(nint hwnd, uint msg, nuint w, nint l);

    [DllImport("user32.dll")] private static extern bool DrawIconEx(nint dc, int x, int y, nint icon,
        int width, int height, uint step, nint brush, uint flags);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateBitmap(int w, int h, uint planes, uint depth, nint bits);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(nint dc, int x, int y);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);

    // 通知領域に渡した HICON 自体を描画し、青い中央部と白い画面枠を確認する。
    private static void CheckArtwork(nint icon)
    {
        var dc = CreateCompatibleDC(0);
        var bitmap = CreateBitmap(32, 32, 1, 32, 0);
        var old = SelectObject(dc, bitmap);
        try
        {
            if (!DrawIconEx(dc, 0, 0, icon, 32, 32, 0, 0, 3)) throw new InvalidDataException("Icon draw failed.");
            uint center = GetPixel(dc, 16, 16);
            if ((center & 255) > 100 || ((center >> 16) & 255) < 170 ||
                !Enumerable.Range(5, 4).Any(y => (GetPixel(dc, 18, y) & 255) > 155))
                throw new InvalidDataException("Unexpected tray artwork.");
        }
        finally
        {
            SelectObject(dc, old);
            DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }

    internal static void Run()
    {
        StartupSelfTest.Run();
        var hwnd = CreateWindowExW(0, "STATIC", "Mirror test", 0x00CF0000, 0, 0, 120, 80, 0, 0, 0, 0);
        if (hwnd == 0 || Marshal.SizeOf<TrayIcon.IconData>() != 976) throw new InvalidDataException("Tray ABI failed.");
        using var icons = new WindowIcons(hwnd);
        try
        {
            if (icons.Small == 0 || SendMessageW(hwnd, 0x7F, 0, 0) != icons.Small)
                throw new InvalidDataException("Window icon missing.");
            // CI では Explorer がない場合もあるため、通知領域の登録応答のみ模擬する。
            var pending = new Queue<Action>();
            uint callback = 0, id = 0;
            bool available = false, removed = false;
            bool Notify(uint op, ref TrayIcon.IconData data)
            {
                if (op == 0)
                {
                    if (data.Icon != icons.Small || (data.Flags & 2) == 0) throw new InvalidDataException("Tray icon mismatch.");
                    CheckArtwork(data.Icon);
                }
                callback = data.Message;
                id = data.Id;
                if (op == 2) removed = true;
                return available;
            }
            void Drain()
            {
                while (pending.TryDequeue(out var action)) action();
            }
            using (var tray = new TrayIcon(hwnd, pending.Enqueue, () => throw new InvalidDataException(), icons.Small, Notify))
            {
                if (tray.Enable() || tray.Hide()) throw new InvalidDataException("Missing shell accepted.");
                available = true;
                if (!tray.Enable()) throw new InvalidDataException("Subclass failed.");
                ShowWindow(hwnd, 1);
                if (!tray.Hide() || IsWindowVisible(hwnd)) throw new InvalidDataException("Automatic hide failed.");
                tray.Restore();
                if (!IsWindowVisible(hwnd)) throw new InvalidDataException("Automatic restore failed.");
                ShowWindow(hwnd, 6);
                Drain();
                if (IsWindowVisible(hwnd)) throw new InvalidDataException("Tray hide failed.");
                SendMessageW(hwnd, callback, id, 0x202);
                Drain();
                if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) throw new InvalidDataException("Tray restore failed.");
            }
            if (!removed) throw new InvalidDataException("Tray removal failed.");
            Console.WriteLine("PASS: Mirror tray artwork and window icon match");
            using var actual = new TrayIcon(hwnd, pending.Enqueue, () => { }, icons.Small);
            Console.WriteLine(actual.Enable() ? "PASS: native tray registration" : "SKIP: notification area unavailable");
            Console.WriteLine("PASS: tray ABI, missing shell, minimize, click restore and removal");
        }
        finally { DestroyWindow(hwnd); }
    }
}
