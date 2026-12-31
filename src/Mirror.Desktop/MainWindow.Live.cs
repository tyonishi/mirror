using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Mirror.Probe;
using Mirror.Audio;
using Mirror.VideoDecoder;
using System.Runtime.InteropServices.WindowsRuntime;

namespace Mirror.Desktop;

/// <summary>Explicit personal live test, using the Windows H.264 MFT directly.</summary>
public sealed partial class MainWindow
{
    private readonly Image LivePlayer = new() { Visibility=Visibility.Collapsed, Stretch=Stretch.Uniform };
    private CancellationTokenSource? _liveStop;
    private readonly AudioPlaybackOptions _audioOptions=new();
    private CancellationTokenSource? _sessionStop;
    private readonly object _playbackGate = new();
    private PlaybackContext? _playback;
    private WriteableBitmap? _bitmap;
    private DecodedFrame? _displayedFrame;
    private bool _liveViewing;
    private (string Scope, string Fingerprint)? _peerIdentity;

    private void UpdatePeerTitle(ConnectionPolicy policy)
    {
        if (!_liveViewing) return;
        TitleStatusText.Text = _peerIdentity is { } peer
            ? policy.PeerTitle(peer.Scope, peer.Fingerprint) : "接続中";
    }

    private int _offered,_submitted,_decoded,_displayed,_dropped,_displaySkipped,_changes;
    private readonly List<Task> _decoderTasks=new();

    private sealed class PlaybackContext(LiveVideoSample first)
    {
        public readonly int Width=first.Width,Height=first.Height;
        public readonly byte[] Configuration=first.CodecConfiguration;
        public readonly VideoFrameQueue Frames = new();
        public DecodedFrame? Latest;
        public int DisplayQueued;
        public uint PreviousSignature;
        public bool HasSignature;
        public bool Matches(LiveVideoSample sample)=>Width==sample.Width && Height==sample.Height &&
            Configuration.AsSpan().SequenceEqual(sample.CodecConfiguration);
    }

    private async Task StartReceiver(LanInterface network, bool hideWhenReady = false)
    {
        if(_liveStop is not null)return;
        _liveStop=new CancellationTokenSource();
        var token=_liveStop.Token;
        _offered=_submitted=_decoded=_displayed=_dropped=_displaySkipped=_changes=0;
        _playback=null;
        UpdateReceiverLabel();
        SetWaitingStatus(false,true);
        try
        {
            await Task.Run(()=>LiveReceiver.Run(network,_receiver,OfferFrame,token,
                (address, fingerprint, ct) => ApproveConnectionAsync(network, address, fingerprint, ct),
                OnPeerDisconnected,session=>Volatile.Write(ref _sessionStop,session),_audioOptions,
                () => DispatcherQueue.TryEnqueue(() =>
                {
                    if (token.IsCancellationRequested) return;
                    SetWaitingStatus(true, true);
                    if (!ConnectionPolicy.Update(PolicyPath, p => p with { LastScope = network.CanRemember ? network.Scope : null }))
                    {
                        FooterText.Text = "LANの選択を保存できませんでした";
                    }
                    else if (hideWhenReady && Volatile.Read(ref _sessionStop) is null && !_closingReceiver)
                    {
                        _tray.Hide();
                    }
                })));
        }
        catch(Exception ex) when(ex is not OperationCanceledException)
        {
            Console.WriteLine("Receiver ended: "+ex.GetType().Name);
            if (!token.IsCancellationRequested)
            {
                WaitStatus.Text="受信エンジン起動失敗";
                FooterText.Text="受信停止";
                _receiverError=true;
            }
        }
        finally
        {
            ClosePlayback();
            _liveStop.Cancel();
            try{await Task.WhenAll(_decoderTasks);}catch(OperationCanceledException){}
            _decoderTasks.Clear();
            Console.WriteLine($"Direct video totals: received={_offered}, input={_submitted}, decoded={_decoded}, UI={_displayed}, content-change-samples={_changes}, input-dropped={_dropped}, UI-skipped={_displaySkipped}");
            _liveStop.Dispose();
            _liveStop=null;
            if(_liveViewing)EndLiveView();
            SetWaitingStatus(false,false);
        }
    }

    private void ClosePlayback()
    {
        lock (_playbackGate)
        {
            var old = Interlocked.Exchange(ref _playback, null);
            if (old is null) return;
            Interlocked.Add(ref _dropped, old.Frames.Complete());
            Interlocked.Exchange(ref old.Latest, null);
        }
    }

    private void OfferFrame(LiveVideoSample frame)
    {
        if (_liveStop?.IsCancellationRequested != false) return;
        int offered = Interlocked.Increment(ref _offered);
        lock (_playbackGate)
        {
            var playback = _playback;
            if (playback is null || !playback.Matches(frame))
            {
                if (!frame.KeyFrame)
                {
                    Interlocked.Increment(ref _dropped);
                    return;
                }
                // 切り替え中も待機キューは一つだけにする。
                if (playback is not null)
                {
                    Console.WriteLine($"Video configuration changed: {playback.Width}x{playback.Height} -> {frame.Width}x{frame.Height}; rebuilding MFT.");
                    ClosePlayback();
                }
                var next = new PlaybackContext(frame);
                if (next.Frames.Offer(frame) != 0)
                {
                    Interlocked.Increment(ref _dropped);
                    return;
                }
                Volatile.Write(ref _playback, next);
                var token = _liveStop.Token;
                _decoderTasks.RemoveAll(task => task.IsCompleted);
                _decoderTasks.Add(Task.Factory.StartNew(() => Decode(next, token), token,
                    TaskCreationOptions.LongRunning, TaskScheduler.Default));
                return;
            }
            Interlocked.Add(ref _dropped, playback.Frames.Offer(frame));
        }
        if(offered%300==0)Console.WriteLine($"Direct video: received={offered}, input={_submitted}, decoded={_decoded}, UI={_displayed}, changed={_changes}, input-dropped={_dropped}, UI-skipped={_displaySkipped}");
    }

    private void Decode(PlaybackContext context,CancellationToken token)
    {
        try
        {
            using var decoder=new H264Decoder(context.Width,context.Height);
            while(context.Frames.WaitToReadAsync(token).AsTask().GetAwaiter().GetResult())
            {
                if(!ReferenceEquals(context,Volatile.Read(ref _playback)))return;
                if(!context.Frames.TryRead(out var sample))continue;
                byte[] bytes=sample.KeyFrame?[..sample.CodecConfiguration,..sample.AnnexB]:sample.AnnexB;
                decoder.Submit(bytes,sample.KeyFrame,sample.Discontinuous,frame=>OfferDecoded(context,frame));
                Interlocked.Increment(ref _submitted);
            }
        }
        catch(OperationCanceledException){}
        catch(Exception ex)
        {
            if(ReferenceEquals(context,Volatile.Read(ref _playback)))
            {
                Console.WriteLine($"MFT error: {ex.GetType().Name}; HRESULT=0x{ex.HResult:X8}");
                _liveStop?.Cancel();
            }
        }
    }

    private void OfferDecoded(PlaybackContext context,DecodedFrame frame)
    {
        if(!ReferenceEquals(context,Volatile.Read(ref _playback)))return;
        int decoded=Interlocked.Increment(ref _decoded);
        // Only a count of changed sampled pixels is recorded; never retain a video
        // frame or publish a frame hash to the log.
        uint signature=0;
        for(int i=0;i<frame.Bgra.Length;i+=257)
            signature=unchecked(signature*31+frame.Bgra[i]);
        if(!context.HasSignature || signature!=context.PreviousSignature)Interlocked.Increment(ref _changes);
        context.PreviousSignature=signature;context.HasSignature=true;
        if(Interlocked.Exchange(ref context.Latest,frame) is not null)Interlocked.Increment(ref _displaySkipped);
        ScheduleDisplay(context);
        if(decoded%300==0)Console.WriteLine($"MFT output: decoded={decoded}, distinct-sample-transitions={_changes}, displayed={_displayed}");
    }

    private void ScheduleDisplay(PlaybackContext context)
    {
        if(Interlocked.Exchange(ref context.DisplayQueued,1)!=0)return;
        DispatcherQueue.TryEnqueue(()=>
        {
            try
            {
                if(!ReferenceEquals(context,Volatile.Read(ref _playback)))return;
                var frame=Interlocked.Exchange(ref context.Latest,null);
                if(frame is null)return;
                if(!_liveViewing)
                {
                    SetPreview(true);
                    _liveViewing=true;
                    PreviewFrame.Visibility=Visibility.Collapsed;
                    LivePlayer.Visibility=Visibility.Visible;
                    FitButton.IsEnabled=false;
                    AudioButton.IsEnabled=true;
                    UpdateAudioButton();
                    DisconnectButton.Content="切断";
                    UpdatePeerTitle(ConnectionPolicy.Read(PolicyPath));
                    if(TitleStatus.Children[0] is Microsoft.UI.Xaml.Shapes.Ellipse dot)
                        dot.Fill=new SolidColorBrush(Microsoft.UI.Colors.SeaGreen);
                }
                if(_bitmap is null || _bitmap.PixelWidth!=frame.Width || _bitmap.PixelHeight!=frame.Height)
                {
                    _bitmap=new WriteableBitmap(frame.Width,frame.Height);
                    LivePlayer.Source=_bitmap;
                    FooterText.Text=$"映像・{context.Width} × {context.Height}";
                    Console.WriteLine($"Direct UI frame: {frame.Width}x{frame.Height}.");
                }
                using var output=_bitmap.PixelBuffer.AsStream();
                output.Seek(0,SeekOrigin.Begin);
                output.Write(frame.Bgra,0,frame.Bgra.Length);
                _bitmap.Invalidate();
                _displayedFrame=frame;
                CaptureButton.IsEnabled=true;
                Interlocked.Increment(ref _displayed);
            }
            catch(Exception ex)
            {
                Console.WriteLine("Direct rendering failed: "+ex.GetType().Name);
                _liveStop?.Cancel();
            }
            finally
            {
                Interlocked.Exchange(ref context.DisplayQueued,0);
                if(Volatile.Read(ref context.Latest) is not null &&
                    ReferenceEquals(context,Volatile.Read(ref _playback)))ScheduleDisplay(context);
            }
        });
    }

    private void StopPeerSession()
    {
        try { Volatile.Read(ref _sessionStop)?.Cancel(); }
        catch(ObjectDisposedException) { }
    }

    private void OnPeerDisconnected()
    {
        ClosePlayback();
        DispatcherQueue.TryEnqueue(()=>
        {
            bool approved = _peerIdentity.HasValue;
            _peerIdentity = null;
            if(Volatile.Read(ref _playback) is not null)return;
            if(_liveViewing)EndLiveView();
            if (_liveStop?.IsCancellationRequested == false)
            {
                SetWaitingStatus(true, true);
                if (approved && !_closingReceiver && Volatile.Read(ref _sessionStop) is null &&
                    ConnectionPolicy.Read(PolicyPath).TrayAfterDisconnect) _tray.Hide();
            }
        });
    }

    private void EndLiveView()
    {
        _liveViewing=false;
        ClosePlayback();
        LivePlayer.Source=null;_bitmap=null;
        _displayedFrame=null;
        CaptureButton.IsEnabled=false;
        AudioButton.IsEnabled=false;
        LivePlayer.Visibility=Visibility.Collapsed;
        PreviewFrame.Visibility=Visibility.Visible;
        FitButton.IsEnabled=true;
        TitleStatusText.Text="プレビュー";
        if(TitleStatus.Children[0] is Microsoft.UI.Xaml.Shapes.Ellipse dot)
            dot.Fill=new SolidColorBrush(Windows.UI.Color.FromArgb(255,209,142,25));
        SetPreview(false);
    }
}