using Mirror.VideoDecoder;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

internal static class ScreenshotSelfTest
{
    internal static async Task Run()
    {
        byte[] bgra = [0,0,255,255, 0,255,0,255, 255,0,0,255, 255,255,255,255];
        using var stream = new InMemoryRandomAccessStream();
        await ScreenshotEncoder.SavePngAsync(new DecodedFrame(bgra, 2, 2), stream);
        stream.Seek(0);
        BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream);
        using SoftwareBitmap bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
        if (bitmap.PixelWidth != 2 || bitmap.PixelHeight != 2 || stream.Size < 32)
            throw new InvalidDataException("Invalid PNG dimensions.");
        byte[] decoded = (await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
            new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage)).DetachPixelData();
        if (!decoded.SequenceEqual(bgra))
            throw new InvalidDataException("PNG pixel mismatch.");
        Console.WriteLine("PASS: screenshot PNG round trip 2x2 with exact pixels");
    }
}