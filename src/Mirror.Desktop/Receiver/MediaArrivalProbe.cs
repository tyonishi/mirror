using System.Buffers.Binary;
using Mirror.Audio;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace Mirror.Probe;

/// <summary>Bounded receive-only test for the user's selected iPhone. No media is saved or rendered.</summary>
internal sealed class MediaArrivalProbe : IAsyncDisposable
{
    private readonly IPAddress _local;
    private readonly IPAddress _peer;
    private readonly CancellationTokenSource _stop;
    private readonly List<Task> _tasks = new();
    private readonly List<UdpClient> _udp = new();
    private TcpListener? _video;
    private bool _initial;
    private UdpClient? _audioData, _audioControl;
    private ulong? _videoStreamId;
    private readonly Action? _onVideoEnded;
    private int _videoFrames;
    private readonly Action<LiveVideoSample>? _onFrame;
    private byte[]? _sessionKey, _audioIv;
    private readonly AudioPlaybackOptions? _audioOptions;
    private int _audioCodec;
    private StreamCipher? _cipher;

    public MediaArrivalProbe(IPAddress local, IPAddress peer, CancellationToken token, Action<LiveVideoSample>? onFrame = null, Action? onVideoEnded = null, AudioPlaybackOptions? audio = null)
    {
        _local = local;
        _peer = peer;
        _onFrame = onFrame; _onVideoEnded=onVideoEnded; _audioOptions=audio;
        _stop = CancellationTokenSource.CreateLinkedTokenSource(token);
    }

    public async Task<byte[]> Initial(Dictionary<string,object> dict, SessionCompatibility compat, PairingProbe? pairing, CancellationToken token)
    {
        if (_initial || !dict.TryGetValue("ekey",out var wrapped) || wrapped is not byte[] ekey || ekey.Length != 72 ||
            !dict.TryGetValue("eiv",out var iv) || iv is not byte[] eiv || eiv.Length != 16 ||
            !dict.TryGetValue("timingPort",out var value) || value is not ulong port || port is 0 or > 65535)
            throw new InvalidDataException("Invalid initial media setup");
        byte[]? key=compat.Unwrap(ekey);
        if (key is null) throw new InvalidDataException("Compatibility key operation failed");
        try
        {
            if(_onFrame is not null || _audioOptions is not null)
            {
                _sessionKey=await (pairing ?? throw new InvalidDataException("No verified pairing")).Exchange("derive-media",key,token);
                if(_sessionKey is null || _sessionKey.Length!=16) throw new InvalidDataException("Invalid media key");
            }
        }
        finally { CryptographicOperations.ZeroMemory(key); }
        CryptographicOperations.ZeroMemory(ekey);
        if(_audioOptions is not null) _audioIv=eiv.ToArray();
        CryptographicOperations.ZeroMemory(eiv);
        var socket=MakeUdp();
        _tasks.Add(Timing(socket,(int)port,_stop.Token));
        _initial=true;
        Console.WriteLine("Initial SETUP accepted: timing socket bound; arrival-only test.");
        return BinaryPlist.Write(new(){{"timingPort",LocalPort(socket)},{"eventPort",0}});
    }

    public byte[] Streams(Dictionary<string,object> dict)
    {
        if(!_initial || !dict.TryGetValue("streams",out var value) ||
            value is not object[] streams || streams.Length is < 1 or > 2)
            throw new InvalidDataException("Invalid stream setup");
        var response=new List<object>();
        var seen=new HashSet<ulong>();
        foreach (var item in streams)
        {
            if (item is not Dictionary<string,object> stream || !stream.TryGetValue("type",out var t) ||
                t is not ulong type || !seen.Add(type))
                throw new InvalidDataException("Invalid or duplicate stream descriptor");
            if(type==110)
            {
                ulong? streamId=stream.TryGetValue("streamConnectionID",out var id) && id is ulong numeric ? numeric : null;
                if(_video is not null && _videoStreamId!=streamId)
                    throw new InvalidDataException("New video connection ID requires reconnect");
                if(_video is null)
                {
                    if(_onFrame is not null)
                    {
                        if(streamId is null || _sessionKey is null) throw new InvalidDataException("Missing video connection ID");
                        _cipher=new StreamCipher(_sessionKey,streamId.Value);
                    }
                    _videoStreamId=streamId;
                    _video=new TcpListener(_local,0);
                    _video.Start(1);
                    _tasks.Add(Video(_video,_stop.Token));
                }
                response.Add(new Dictionary<string,object>{{"type",110},{"dataPort",((IPEndPoint)_video.LocalEndpoint).Port}});
            }
            else if(type==96)
            {
                int codec=stream.TryGetValue("ct",out var ct) && ct is ulong c && c<=int.MaxValue ? (int)c : 0;
                if(_audioData is not null && codec!=_audioCodec)
                {
                    _audioData.Dispose(); _udp.Remove(_audioData); _audioData=null;
                    _audioControl?.Dispose(); if(_audioControl is not null)_udp.Remove(_audioControl); _audioControl=null;
                }
                if(_audioData is null)
                {
                    _audioCodec=codec;
                    _tasks.RemoveAll(task=>task.IsCompleted);
                    _audioData=MakeUdp();
                    _audioControl=MakeUdp();
                    if(_audioOptions is not null && _sessionKey is not null && _audioIv is not null && codec is 4 or 8)
                    {
                        Console.WriteLine($"Audio setup: supported AAC codec={codec}.");
                        var receiver=new AudioRtpReceiver(_peer,_sessionKey,_audioIv,codec,_audioOptions);
                        _tasks.Add(receiver.Run(_audioData,_stop.Token));
                    }
                    else
                    {
                        Console.WriteLine($"Audio setup: playback unavailable for codec={codec}.");
                        _tasks.Add(Discard(_audioData,_stop.Token));
                    }
                    _tasks.Add(Discard(_audioControl,_stop.Token));
                }
                response.Add(new Dictionary<string,object>{{"type",96},{"dataPort",LocalPort(_audioData)},{"controlPort",LocalPort(_audioControl!)}});
            }
            else throw new InvalidDataException("Unsupported stream type");
        }
        Console.WriteLine("Stream SETUP: video listener bound="+(_video is not null)+", audio sockets="+(_audioData is not null));
        return BinaryPlist.Write(new(){{"streams",response.ToArray()}});
    }

    public void AudioMode(Dictionary<string,object> message)
    {
        if(!message.TryGetValue("audioMode",out var mode) || mode is not string text || text.Length is <1 or >32 ||
            !text.All(c=>char.IsAsciiLetter(c)))
            throw new InvalidDataException("Invalid audio mode");
        // Accept the control notification, but do not claim audio decoding or playback.
        Console.WriteLine("Audio mode notification accepted.");
    }

    public bool Teardown(Dictionary<string,object>? message)
    {
        if(message is null || !message.TryGetValue("streams",out var raw))return true;
        if(raw is not object[] streams || streams.Length>2)throw new InvalidDataException("Invalid teardown streams");
        if(streams.Length==0)return true;
        bool video=false,audio=false;
        foreach(var item in streams)
        {
            if(item is not Dictionary<string,object> stream || !stream.TryGetValue("type",out var t) ||
                t is not ulong type)throw new InvalidDataException("Invalid teardown stream");
            if(type==110)video=true;
            else if(type==96)audio=true;
            else throw new InvalidDataException("Unsupported teardown stream");
        }
        if(audio)
        {
            if(_audioData is not null){_audioData.Dispose();_udp.Remove(_audioData);_audioData=null;}
            if(_audioControl is not null){_audioControl.Dispose();_udp.Remove(_audioControl);_audioControl=null;}
            Console.WriteLine("Audio-only stream ended.");
        }
        return video;
    }

    private UdpClient MakeUdp()
    {
        var socket=new UdpClient(new IPEndPoint(_local,0));
        _udp.Add(socket);
        return socket;
    }

    private static int LocalPort(UdpClient socket) => ((IPEndPoint)socket.Client.LocalEndPoint!).Port;

    private async Task Timing(UdpClient socket,int port,CancellationToken token)
    {
        var remote=new IPEndPoint(_peer,port);
        // Standard AirPlay timing request, only directed at the selected local peer.
        byte[] request=new byte[32];
        request[0]=0x80;request[1]=0xd2;request[3]=7;
        try
        {
            while(!token.IsCancellationRequested)
            {
                var now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()+2208988800000L;
                BinaryPrimitives.WriteUInt32BigEndian(request.AsSpan(24,4),(uint)(now/1000));
                BinaryPrimitives.WriteUInt32BigEndian(request.AsSpan(28,4),(uint)((now%1000)*4294967296L/1000));
                await socket.SendAsync(request,remote,token);
                using var wait=CancellationTokenSource.CreateLinkedTokenSource(token);
                wait.CancelAfter(TimeSpan.FromMilliseconds(700));
                try { await socket.ReceiveAsync(wait.Token); } catch(OperationCanceledException) when (!token.IsCancellationRequested) {}
                await Task.Delay(700,token);
            }
        }
        catch(OperationCanceledException) {}
        catch(SocketException) { if(!token.IsCancellationRequested) Console.WriteLine("Timing socket ended."); }
    }

    private static async Task Discard(UdpClient socket,CancellationToken token)
    {
        try { while (!token.IsCancellationRequested) await socket.ReceiveAsync(token); }
        catch(OperationCanceledException) {}
        catch(SocketException) {}
        catch(ObjectDisposedException) {}
    }

    private async Task Video(TcpListener listener,CancellationToken token)
    {
        try
        {
            while(!token.IsCancellationRequested)
            {
                using var client=await listener.AcceptTcpClientAsync(token);
                if(!((IPEndPoint)client.Client.RemoteEndPoint!).Address.Equals(_peer))continue;
                Console.WriteLine("Target opened video socket; media payload will not be stored.");
                var header=new byte[128];
                var block=new byte[65536];
                byte[]? codec=null;int width=0,height=0;
                using var stream=client.GetStream();
                while(!token.IsCancellationRequested)
                {
                    await stream.ReadExactlyAsync(header,token);
                    uint count=BinaryPrimitives.ReadUInt32LittleEndian(header);
                    if(count>8*1024*1024)throw new InvalidDataException("Oversized video packet");
                    if (_onFrame is not null && count>0 && header[4] is 0 or 1)
                    {
                        var payload=new byte[checked((int)count)];
                        try
                        {
                            await stream.ReadExactlyAsync(payload,token);
                            if(header[4]==1)
                            {
                                (codec,width,height)=AvcSamples.Configuration(payload);
                                Console.WriteLine("AVC configuration received: "+width+"x"+height);
                            }
                            else
                            {
                                (_cipher ?? throw new InvalidDataException("Media key unavailable")).Transform(payload);
                                if(codec is not null)
                                {
                                    var (sample,isKey)=AvcSamples.AnnexB(payload);
                                    _onFrame(new LiveVideoSample(sample,isKey,codec,width,height) { SenderTime=BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(8,8)) });
                                }
                            }
                        }
                        finally{CryptographicOperations.ZeroMemory(payload);}
                    }
                    else
                    {
                        int remaining=checked((int)count);
                        while(remaining>0)
                        {
                            int n=Math.Min(remaining,block.Length);
                            await stream.ReadExactlyAsync(block.AsMemory(0,n),token);
                            remaining-=n;
                        }
                        CryptographicOperations.ZeroMemory(block);
                    }
                    if(header[4]==0 && count>0 && ++_videoFrames is 1 or 30 or 120)
                        Console.WriteLine("Video packets received: "+_videoFrames+" (encrypted arrival only)");
                }
            }
        }
        catch(OperationCanceledException) {}
        catch(IOException) { Console.WriteLine("Video socket closed."); }
        finally { if (!token.IsCancellationRequested) _onVideoEnded?.Invoke(); }
    }

    public static async Task SelfTest()
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var ended=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var probe=new MediaArrivalProbe(IPAddress.Loopback,IPAddress.Loopback,timeout.Token,onVideoEnded:()=>ended.TrySetResult());
        try
        {
            probe.Streams(new(){{"streams",new object[]{new Dictionary<string,object>{{"type",110UL}}}}});
            throw new Exception("Unauthenticated stream accepted");
        }
        catch(InvalidDataException) {}
        // The synthetic test bypasses only the initial state, not a real sender or its authentication.
        probe._initial=true;
        var response=PlistReader.Parse(probe.Streams(new(){{"streams",new object[]{
            new Dictionary<string,object>{{"type",110UL}}
        }}}));
        int port=checked((int)(ulong)((Dictionary<string,object>)((object[])response["streams"])[0])["dataPort"]);
        using var sender=new TcpClient();
        await sender.ConnectAsync(IPAddress.Loopback,port,timeout.Token);
        byte[] header=new byte[128];
        BinaryPrimitives.WriteUInt32LittleEndian(header,8);
        using var stream=sender.GetStream();
        await stream.WriteAsync(header.AsMemory(0,50),timeout.Token);
        await stream.WriteAsync(header.AsMemory(50),timeout.Token);
        await stream.WriteAsync(new byte[8],timeout.Token);
        while(Volatile.Read(ref probe._videoFrames)==0) await Task.Delay(20,timeout.Token);
        if(probe._videoFrames!=1)throw new InvalidDataException("Frame count mismatch");
        var audioRequest=new Dictionary<string,object>{{"streams",new object[]{new Dictionary<string,object>{{"type",96UL}}}}};
        var firstAudio=PlistReader.Parse(probe.Streams(audioRequest));
        var nextAudio=PlistReader.Parse(probe.Streams(audioRequest));
        ulong DataPort(Dictionary<string,object> result)=>(ulong)((Dictionary<string,object>)((object[])result["streams"])[0])["dataPort"];
        if(DataPort(firstAudio)!=DataPort(nextAudio))throw new InvalidDataException("Repeat setup switched audio port");
        probe.AudioMode(new(){{"audioMode","moviePlayback"}});
        if(probe.Teardown(new(){{"streams",new object[]{new Dictionary<string,object>{{"type",96UL}}}}}))
            throw new InvalidDataException("Audio-only teardown ended video");
        if(probe._audioData is not null || probe._video is null)
            throw new InvalidDataException("Audio-only teardown did not preserve video");
        probe.Streams(audioRequest);
        if(!probe.Teardown(new(){{"streams",new object[]{new Dictionary<string,object>{{"type",110UL}}}}}))
            throw new InvalidDataException("Video teardown did not end session");
        sender.Close();
        await ended.Task.WaitAsync(timeout.Token);
        Console.WriteLine("PASS: fragmented video arrival, incremental audio setup, mode notification, audio-only/video teardown, peer disconnect, invalid state rejection");
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _video?.Stop();
        foreach(var socket in _udp)socket.Dispose();
        try{await Task.WhenAll(_tasks);}catch(OperationCanceledException){}catch(ObjectDisposedException){}catch(SocketException){}catch(InvalidDataException){}
        Console.WriteLine("Video arrival total: "+_videoFrames);
        _cipher?.Dispose();
        if(_sessionKey is not null)CryptographicOperations.ZeroMemory(_sessionKey);
        if(_audioIv is not null)CryptographicOperations.ZeroMemory(_audioIv);
        _stop.Dispose();
    }
}