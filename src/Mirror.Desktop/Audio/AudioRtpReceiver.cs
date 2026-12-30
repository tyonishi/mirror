using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading.Channels;

namespace Mirror.Audio;

/// <summary>Receives only the authenticated local peer's negotiated AAC stream.</summary>
internal sealed class AudioRtpReceiver
{
    private readonly IPAddress _peer;
    private readonly byte[] _key, _iv;
    private readonly int _codec;
    private readonly AudioPlaybackOptions _options;
    private readonly Channel<Packet> _queue = Channel.CreateBounded<Packet>(new BoundedChannelOptions(180)
    {
        SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait
    });
    private sealed record Packet(byte[] Payload, ushort Sequence, long Arrival);
    private int _received, _decoded, _played, _dropped, _errors, _duplicates, _empty;

    internal AudioRtpReceiver(IPAddress peer, byte[] key, byte[] iv, int codec, AudioPlaybackOptions options)
    {
        _peer=peer; _key=key.ToArray(); _iv=iv.ToArray(); _codec=codec; _options=options;
    }

    internal static bool TryReadRtp(ReadOnlySpan<byte> data, out ushort sequence, out int offset, out int length)
    {
        sequence=0; offset=0; length=0;
        if(data.Length<13 || data.Length>8204 || (data[0]>>6)!=2 || (data[1]&0x7f)!=96) return false;
        offset=12+(data[0]&15)*4;
        if(offset>data.Length) return false;
        if((data[0]&16)!=0)
        {
            if(offset+4>data.Length)return false;
            offset+=4+4*BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset+2,2));
        }
        if(offset>=data.Length)return false;
        length=data.Length-offset;
        if((data[0]&32)!=0)
        {
            int padding=data[^1];
            if(padding==0 || padding>=length)return false;
            length-=padding;
        }
        sequence=BinaryPrimitives.ReadUInt16BigEndian(data.Slice(2,2));
        return length<=8192;
    }

    internal static byte[] Decrypt(ReadOnlySpan<byte> input, byte[] key, byte[] iv)
    {
        var plaintext=input.ToArray();
        int blocks=input.Length&~15;
        if(blocks==0)return plaintext;
        using var aes=Aes.Create();
        aes.Key=key;
        aes.DecryptCbc(input[..blocks],iv,plaintext.AsSpan(0,blocks),PaddingMode.None);
        return plaintext;
    }

    internal async Task Run(UdpClient socket, CancellationToken token)
    {
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(token);
        var playback=Task.Run(()=>Playback(stop.Token),CancellationToken.None);
        ushort latest=0;
        bool haveLatest=false;
        try
        {
            while(!stop.IsCancellationRequested)
            {
                var datagram=await socket.ReceiveAsync(stop.Token);
                if(!datagram.RemoteEndPoint.Address.Equals(_peer) ||
                    !TryReadRtp(datagram.Buffer,out var seq,out int offset,out int len))continue;
                Interlocked.Increment(ref _received);
                if(_received==1)Console.WriteLine($"Audio RTP arrived: codec={_codec}.");
                if(haveLatest && unchecked((short)(seq-latest))<=0)
                {
                    Interlocked.Increment(ref _duplicates);
                    continue;
                }
                latest=seq; haveLatest=true;
                // The sender can repeat access units and send a no-audio marker.
                // Remove these before queueing so they do not fill the delay buffer.
                if(len==4 && datagram.Buffer.AsSpan(offset,len).SequenceEqual(new byte[]{0,0x68,0x34,0}))
                {
                    Interlocked.Increment(ref _empty);
                    continue;
                }
                var packet=new Packet(datagram.Buffer.AsSpan(offset,len).ToArray(),seq,Stopwatch.GetTimestamp());
                if(!_queue.Writer.TryWrite(packet))Interlocked.Increment(ref _dropped);
            }
        }
        catch(OperationCanceledException) {}
        catch(ObjectDisposedException) {}
        catch(SocketException) {}
        finally
        {
            stop.Cancel();
            _queue.Writer.TryComplete();
            await playback;
            CryptographicOperations.ZeroMemory(_key);
            CryptographicOperations.ZeroMemory(_iv);
            _options.AvailabilityChanged?.Invoke(false);
            Console.WriteLine($"Audio totals: received={_received}, decoded={_decoded}, queued-to-output={_played}, dropped={_dropped}, duplicates={_duplicates}, empty={_empty}, decode-errors={_errors}");
        }
    }

    private async Task Playback(CancellationToken token)
    {
        try
        {
            using var decoder=new AudioDecoder(_codec);
            using var player=new WaveOutPlayer();
            _options.AvailabilityChanged?.Invoke(true);
            short[] pcm=new short[4096];
            ushort previous=0;
            bool havePrevious=false, wasMuted=false;
            await foreach(var packet in _queue.Reader.ReadAllAsync(token))
            {
                if(havePrevious)
                {
                    short advance=unchecked((short)(packet.Sequence-previous));
                    if(advance<=0){_dropped++;continue;}
                    if(advance>1)_dropped+=advance-1;
                }
                havePrevious=true; previous=packet.Sequence;
                // Match the current measured video decode buffering approximately.
                // Absolute A/V synchronization using sender clock is a separate verification step.
                var wait=TimeSpan.FromMilliseconds(650)-Stopwatch.GetElapsedTime(packet.Arrival);
                if(wait>TimeSpan.Zero)await Task.Delay(wait,token);
                var decrypted=Decrypt(packet.Payload,_key,_iv);
                int samples;
                try { samples=decoder.Decode(decrypted,pcm); }
                finally { CryptographicOperations.ZeroMemory(decrypted); }
                if(samples<0)
                {
                    if(++_errors==1 || _errors%300==0)Console.WriteLine($"Audio AAC decode rejection: {_errors} packets, code={samples}.");
                    continue;
                }
                if(samples==0)continue;
                _decoded++;
                if(_options.Muted)
                {
                    if(!wasMuted)player.Clear();
                    wasMuted=true;
                    continue;
                }
                wasMuted=false;
                if(player.Write(pcm,samples*2))
                {
                    if(++_played==1)Console.WriteLine($"Audio first PCM queued: {samples} stereo samples at 44100 Hz; nonzero={pcm.Take(samples*2).Count(value=>value!=0)}.");
                    if(_played%300==0)Console.WriteLine($"Audio packets received={_received}, decoded={_decoded}, output={_played}, dropped={_dropped}, duplicates={_duplicates}, empty={_empty}, errors={_errors}");
                }
                else _dropped++;
            }
        }
        catch(OperationCanceledException) {}
        catch(Exception ex)
        {
            Console.WriteLine($"Audio playback unavailable: {ex.GetType().Name}");
            // Audio failure must never stop the video session. Drain incoming packets.
            try { await foreach(var unused in _queue.Reader.ReadAllAsync(token)) {} }
            catch(OperationCanceledException) {}
        }
    }
}