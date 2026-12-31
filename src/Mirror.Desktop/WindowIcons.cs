using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Mirror.Desktop;

internal sealed class WindowIcons : IDisposable
{
    private readonly nint _large;
    internal nint Small { get; }

    internal WindowIcons(nint hwnd)
    {
        // タイトルバーと同じ埋め込み PNG から大小を個別生成する。
        // EXE 抽出時の戻り個数やシェルのアイコンキャッシュに依存しない。
        using var png = typeof(WindowIcons).Assembly.GetManifestResourceStream("Mirror.Title.png")!;
        using var buffer = new MemoryStream();
        png.CopyTo(buffer);
        var bytes = buffer.ToArray();
        _large = Create(bytes, GetSystemMetrics(11)); // SM_CXICON
        Small = Create(bytes, GetSystemMetrics(49)); // SM_CXSMICON
        if (_large != 0) SendMessageW(hwnd, 0x80, 1, _large);
        if (Small != 0) SendMessageW(hwnd, 0x80, 0, Small);
    }

    internal static BitmapImage TitleImage()
    {
        using var png = typeof(WindowIcons).Assembly.GetManifestResourceStream("Mirror.Title.png")!;
        using var buffer = new MemoryStream();
        png.CopyTo(buffer);
        buffer.Position = 0;
        using var stream = buffer.AsRandomAccessStream();
        var image = new BitmapImage();
        image.SetSource(stream);
        return image;
    }

    public void Dispose()
    {
        if (Small != 0) DestroyIcon(Small);
        if (_large != 0) DestroyIcon(_large);
    }

    private static nint Create(byte[] png, int size) =>
        CreateIconFromResourceEx(png, (uint)png.Length, true, 0x00030000, size, size, 0);

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern nint CreateIconFromResourceEx(
        byte[] data, uint length, bool icon, uint version, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern nint SendMessageW(nint window, uint msg, nuint w, nint l);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
}
