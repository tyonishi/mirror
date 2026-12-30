using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Mirror.VideoDecoder;

/// <summary>選択されたフレームの可視領域をUIや黒帯を含めずPNGに保存します。</summary>
internal static class ScreenshotEncoder
{
    internal static async Task SavePngAsync(DecodedFrame frame, IRandomAccessStream output)
    {
        if (frame.Width <= 0 || frame.Height <= 0 ||
            frame.Bgra.Length != checked(frame.Width * frame.Height * 4))
        {
            throw new InvalidDataException("Invalid screenshot frame.");
        }

        BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
            (uint)frame.Width, (uint)frame.Height, 96, 96, frame.Bgra);
        await encoder.FlushAsync();
    }
}