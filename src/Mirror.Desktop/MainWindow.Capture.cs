using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;
using Mirror.VideoDecoder;

namespace Mirror.Desktop;

public sealed partial class MainWindow
{
    private bool _captureInProgress;

    /// <summary>現在描画されている実機映像のみを、保存先を選択してPNGへ出力します。</summary>
    private async void CaptureScreenshot(object sender, RoutedEventArgs e)
    {
        if (!_liveViewing || _displayedFrame is not { } frame || _captureInProgress)
        {
            return;
        }

        _captureInProgress = true;
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                SuggestedFileName = $"Mirror-{DateTime.Now:yyyyMMdd-HHmmss}"
            };
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            picker.FileTypeChoices.Add("PNG", new List<string> { ".png" });
            StorageFile? file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            using var stream = await file.OpenAsync(FileAccessMode.ReadWrite);
            stream.Size = 0;
            await ScreenshotEncoder.SavePngAsync(frame, stream);
        }
        catch (Exception ex)
        {
            Console.WriteLine("Screenshot save failed: " + ex.GetType().Name);
            await new ContentDialog
            {
                XamlRoot = Root.XamlRoot,
                RequestedTheme = Root.ActualTheme,
                Title = "スクリーンショット",
                Content = "画像の保存に失敗しました。",
                CloseButtonText = "閉じる"
            }.ShowAsync();
        }
        finally
        {
            _captureInProgress = false;
        }
    }
}