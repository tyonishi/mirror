using System.Text.Json;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;

namespace Mirror.Desktop;

/// <summary>待機画面と映像表示を切り替えるウィンドウです。実機映像がない場合は明示的な試験表示のみを扱います。</summary>
public sealed partial class MainWindow : Window
{
    private bool _preview;
    private bool _landscape;
    private string _receiver = $"Mirror - {Environment.MachineName}";
    private readonly AppWindow _appWindow;
    private const int DwmwaBorderColor = 34;
    private const uint DwmColorNone = 0xFFFFFFFE;
    private const uint DwmColorDefault = 0xFFFFFFFF;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref uint value, int size);

    public MainWindow(bool preview)
    {
        InitializeComponent();
        Viewer.Children.Insert(0, LivePlayer);
        Title = "Mirror";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragRegion);
        _appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(WindowNative.GetWindowHandle(this)));
        _appWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        _appWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        _appWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        Root.SizeChanged += (_, _) => UpdateCaptionSpace();
        _appWindow.Closing += OnWindowClosing;
        Root.Loaded += (_, _) => { UpdateCaptionSpace(); UpdateCaptionColors(); };
        Root.ActualThemeChanged += (_, _) => UpdateCaptionColors();
        var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
        escape.Invoked += (_, args) =>
        {
            if (_appWindow.Presenter.Kind != AppWindowPresenterKind.FullScreen) return;
            SetFullscreen(false);
            args.Handled = true;
        };
        var f11 = new KeyboardAccelerator { Key = VirtualKey.F11 };
        f11.Invoked += (_, args) =>
        {
            if (!_preview) return;
            ToggleFullscreen();
            args.Handled = true;
        };
        Root.KeyboardAccelerators.Add(escape);
        Root.KeyboardAccelerators.Add(f11);
        _appWindow.Changed += (_, args) =>
        {
            if (args.DidPresenterChange) ApplyFullscreenChrome();
        };
        LoadSettings();
        UpdateReceiverLabel();
        SetPreview(preview);
        if(!preview)SetWaitingStatus(false,false);
    }

    /// <summary>標準ウィンドウボタンの表示領域を予約します。</summary>
    private void UpdateCaptionSpace()
    {
        var scale = Root.XamlRoot?.RasterizationScale ?? 1.0;
        CaptionSpace.Width = new GridLength(Math.Max(140, _appWindow.TitleBar.RightInset / scale) + 4);
    }

    /// <summary>アプリの実際のテーマに標準キャプションボタンの配色を合わせます。</summary>
    private void UpdateCaptionColors()
    {
        var dark = Root.ActualTheme == ElementTheme.Dark;
        var titleBar = _appWindow.TitleBar;
        titleBar.ButtonForegroundColor = dark ? Colors.White : Colors.Black;
        titleBar.ButtonInactiveForegroundColor = dark ? Colors.LightGray : Colors.DimGray;
        titleBar.ButtonHoverForegroundColor = dark ? Colors.White : Colors.Black;
        titleBar.ButtonPressedForegroundColor = dark ? Colors.White : Colors.Black;
        titleBar.ButtonHoverBackgroundColor = dark ? Windows.UI.Color.FromArgb(255, 65, 65, 65) : Windows.UI.Color.FromArgb(255, 224, 224, 224);
        titleBar.ButtonPressedBackgroundColor = dark ? Windows.UI.Color.FromArgb(255, 84, 84, 84) : Windows.UI.Color.FromArgb(255, 208, 208, 208);
    }

    private void UpdateReceiverLabel()
    {
        ReceiverName.Text = $"受信名: {_receiver}";
        StepTwo.Text = $"画面ミラーリングから\n{_receiver} を選択";
    }

    /// <summary>実受信と混同しないように、プレビュー状態を明記して画面を切り替えます。</summary>
    private void SetPreview(bool preview)
    {
        if (!preview && _appWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen) SetFullscreen(false);
        _preview = preview;
        WaitingView.Visibility = preview ? Visibility.Collapsed : Visibility.Visible;
        Viewer.Visibility = preview ? Visibility.Visible : Visibility.Collapsed;
        ViewerControls.Visibility = preview ? Visibility.Visible : Visibility.Collapsed;
        TitleStatus.Visibility = preview ? Visibility.Visible : Visibility.Collapsed;
        DisconnectButton.Visibility = preview ? Visibility.Visible : Visibility.Collapsed;
        ReceiverToggle.Visibility = preview ? Visibility.Collapsed : Visibility.Visible;
        DisconnectButton.Content = "閉じる";
        FooterIcon.Visibility = preview ? Visibility.Collapsed : Visibility.Visible;
        FooterText.Text = preview ? "プレビュー · 1170 × 2532 · 実機未接続" : "開発版 · 実機未接続";
        // 待機中は固定サイズ。映像表示中のみリサイズ・最大化を許可する。
        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            if (presenter.State == OverlappedPresenterState.Maximized && !preview) presenter.Restore();
            presenter.IsResizable = true;
            presenter.IsMaximizable = preview;
        }
        _appWindow.Resize(preview ? new SizeInt32(1000, 850) : new SizeInt32(460, 580));
        if (_appWindow.Presenter is OverlappedPresenter finalPresenter)
            finalPresenter.IsResizable = preview;
        if(!preview)SetWaitingStatus(_receiverReady,_liveStop is not null);
    }

    private void RotatePreview(object sender, RoutedEventArgs e)
    {
        _landscape = !_landscape;
        ResizePreview();
    }

    private void ViewerSizeChanged(object sender, SizeChangedEventArgs e) => ResizePreview();

    private void ResizePreview()
    {
        if (_liveViewing || !_preview || Viewer.ActualWidth <= 0 || Viewer.ActualHeight <= 0)
            return;
        var aspect = _landscape ? 2532.0 / 1170 : 1170.0 / 2532;
        var height = Math.Min(Viewer.ActualHeight, Viewer.ActualWidth / aspect);
        PreviewFrame.Width = height * aspect;
        PreviewFrame.Height = height;
        FooterText.Text = _landscape ? "プレビュー · 2532 × 1170 · 実機未接続" : "プレビュー · 1170 × 2532 · 実機未接続";
    }

    private void ToggleFullscreen(object sender, RoutedEventArgs e) => ToggleFullscreen();
    private void ViewerDoubleTapped(object sender, DoubleTappedRoutedEventArgs e) => ToggleFullscreen();
    private void ToggleFullscreen()
    {
        if (!_preview) return;
        SetFullscreen(_appWindow.Presenter.Kind != AppWindowPresenterKind.FullScreen);
    }

    /// <summary>映像表示の閉じる操作はアプリを終了せず、待機状態へ戻します。</summary>
    private void OnWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_preview)
        {
            if(_liveStop is null)return;
            args.Cancel=true;
            if(_closingReceiver)return;
            _closingReceiver=true;
            _liveStop.Cancel();
            _=CloseAfterReceiverAsync();
            return;
        }
        args.Cancel = true;
        DispatcherQueue.TryEnqueue(ReturnToWaiting);
    }

    private async Task CloseAfterReceiverAsync()
    {
        if(_receiverTask is not null)await _receiverTask;
        Close();
    }

    private void SetFullscreen(bool fullscreen)
    {
        _appWindow.SetPresenter(fullscreen ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);
        ApplyFullscreenChrome();
    }

    private void ApplyFullscreenChrome()
    {
        bool fullscreen = _appWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;
        FullscreenBackdrop.Visibility = fullscreen ? Visibility.Visible : Visibility.Collapsed;
        // Windows 11's compositor border is separate from XAML window chrome.
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            uint borderColor = fullscreen ? DwmColorNone : DwmColorDefault;
            DwmSetWindowAttribute(WindowNative.GetWindowHandle(this), DwmwaBorderColor, ref borderColor, sizeof(uint));
        }
        TitleBarGrid.Visibility = fullscreen ? Visibility.Collapsed : Visibility.Visible;
        FooterGrid.Visibility = fullscreen ? Visibility.Collapsed : Visibility.Visible;
        Root.RowDefinitions[0].Height = new GridLength(fullscreen ? 0 : 54);
        Root.RowDefinitions[2].Height = new GridLength(fullscreen ? 0 : 52);
        ResizePreview();
    }

    private void Disconnect(object sender, RoutedEventArgs e) => ReturnToWaiting();

    private void ReturnToWaiting()
    {
        if (_liveViewing) { StopPeerSession(); EndLiveView(); return; }
        if (!_preview) return;
        if (_appWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)
            SetFullscreen(false);
        SetPreview(false);
    }

    /// <summary>受信名・テーマを変更し、診断情報を確認します。</summary>
    private async void OpenSettings(object sender, RoutedEventArgs e)
    {
        var name = new TextBox { Header = "受信名", Text = _receiver, MaxLength = 50, IsEnabled = _liveStop is null };
        var theme = new ComboBox { Header = "テーマ", ItemsSource = new[] { "システム", "ライト", "ダーク" },
            SelectedIndex = Root.RequestedTheme == ElementTheme.Light ? 1 : Root.RequestedTheme == ElementTheme.Dark ? 2 : 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var panel = new StackPanel { Spacing = 14 };
        panel.Children.Add(name);
        panel.Children.Add(theme);
        panel.Children.Add(new TextBlock { Text = _liveStop is null ? "受信エンジン：停止中" : "受信エンジン：動作中（受信名の変更は停止後）", TextWrapping = TextWrapping.Wrap });
        var previewButton = new Button { Content = "映像表示のプレビュー", IsEnabled = _liveStop is null, HorizontalAlignment = HorizontalAlignment.Stretch };
        var dialog = new ContentDialog { XamlRoot = Root.XamlRoot, RequestedTheme = Root.ActualTheme, Title = "設定", Content = panel,
            PrimaryButtonText = "適用", CloseButtonText = "閉じる", DefaultButton = ContentDialogButton.Primary };
        previewButton.Click += (_, _) => { dialog.Hide(); SetPreview(true); };
        panel.Children.Add(previewButton);
        bool aboutRequested=false;
        var aboutButton=new Button{Content="バージョン情報／ライセンス",HorizontalAlignment=HorizontalAlignment.Stretch};
        aboutButton.Click+=(_,_)=>{aboutRequested=true;dialog.Hide();};
        panel.Children.Add(aboutButton);
        var result = await dialog.ShowAsync();
        if(aboutRequested){await ShowAboutAsync();return;}
        if (result != ContentDialogResult.Primary) return;
        if (_liveStop is null && !string.IsNullOrWhiteSpace(name.Text)) { try { _receiver = Mirror.Probe.DirectDiscovery.NormalizeName(name.Text); UpdateReceiverLabel(); } catch(ArgumentException) { FooterText.Text="受信名が長すぎます"; return; } }
        Root.RequestedTheme = theme.SelectedIndex switch { 1 => ElementTheme.Light, 2 => ElementTheme.Dark, _ => ElementTheme.Default };
        SaveSettings();
    }

    // Mirror専用のローカル設定。適用操作時のみ保存され、他のアプリには影響しない。
    private static string SettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Mirror", "settings.json");
    private sealed record Preferences(string ReceiverName, string Theme);
    private void LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return;
            var prefs = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(SettingsPath));
            if (prefs is null) return;
            if (!string.IsNullOrWhiteSpace(prefs.ReceiverName)) { try { _receiver = Mirror.Probe.DirectDiscovery.NormalizeName(prefs.ReceiverName); } catch(ArgumentException) {} }
            if (Enum.TryParse<ElementTheme>(prefs.Theme, out var theme) && Enum.IsDefined(theme)) Root.RequestedTheme = theme;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // 読み取れない設定でアプリの起動を妨げない。
        }
    }
    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            var temp = SettingsPath + ".new";
            File.WriteAllText(temp, JsonSerializer.Serialize(new Preferences(_receiver, Root.RequestedTheme.ToString())));
            File.Move(temp, SettingsPath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            FooterText.Text = "設定を保存できませんでした";
        }
    }
}