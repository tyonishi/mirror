using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Mirror.Probe;

/// <summary>Memory-only video sample from the authorized, non-DRM mirroring session.</summary>
public sealed record LiveVideoSample(byte[] AnnexB, bool KeyFrame, byte[] CodecConfiguration, int Width, int Height)
{
    public long ReceivedAt { get; init; } = System.Diagnostics.Stopwatch.GetTimestamp();
    public bool Discontinuous { get; init; }
    public ulong SenderTime { get; init; }
}

public static class VideoClock
{
    public static bool TryRelativeTicks(ulong first,ulong current,long arrival,long previous,bool initial,out long ticks)
    {
        ticks=arrival;
        if(first==0 || current<first)return false;
        ulong delta=current-first;
        ulong candidate=(delta>>32)*(ulong)TimeSpan.TicksPerSecond+
            (((delta&0xffffffffUL)*(ulong)TimeSpan.TicksPerSecond)>>32);
        if(candidate>=(ulong)TimeSpan.FromMinutes(3).Ticks ||
            Math.Abs((long)candidate-arrival)>=TimeSpan.FromSeconds(2).Ticks ||
            (!initial && (long)candidate<=previous))return false;
        ticks=(long)candidate;
        return true;
    }

    public static void SelfTest()
    {
        const ulong first=100UL<<32;
        if(!TryRelativeTicks(first,first+(1UL<<31),5000000,0,false,out var half)||half!=5000000)
            throw new InvalidDataException("Relative clock half second mismatch");
        if(TryRelativeTicks(first,first-1,10,0,false,out _))throw new InvalidDataException("Backward clock accepted");
        if(TryRelativeTicks(first,first+(30UL<<32),1000,0,false,out _))throw new InvalidDataException("Implausible clock accepted");
        if(TryRelativeTicks(first,first,0,0,false,out _))throw new InvalidDataException("Duplicate clock accepted");
        Console.WriteLine("PASS: sender clock fixed-point deltas and invalid-timestamp fallback");
    }
}

internal sealed class StreamCipher : IDisposable
{
    private readonly Aes _aes=Aes.Create();
    private readonly ICryptoTransform _encrypt;
    private readonly byte[] _counter;
    private readonly byte[] _keystream=new byte[16];
    private int _position=16;

    public StreamCipher(byte[] sessionKey,ulong streamId)
    {
        byte[] Derive(string label)
        {
            byte[] prefix=Encoding.ASCII.GetBytes(label+streamId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            byte[] input=[..prefix,..sessionKey];
            try { return SHA512.HashData(input)[..16]; }
            finally { CryptographicOperations.ZeroMemory(input); }
        }
        byte[] key=Derive("AirPlayStreamKey");
        _counter=Derive("AirPlayStreamIV");
        _aes.Mode=CipherMode.ECB;
        _aes.Padding=PaddingMode.None;
        _aes.Key=key;
        CryptographicOperations.ZeroMemory(key);
        _encrypt=_aes.CreateEncryptor();
    }

    public void Transform(Span<byte> data)
    {
        for (int i=0;i<data.Length;i++)
        {
            if (_position==16)
            {
                _encrypt.TransformBlock(_counter,0,16,_keystream,0);
                for(int j=15;j>=0;j--) if(++_counter[j]!=0)break;
                _position=0;
            }
            data[i]^=_keystream[_position++];
        }
    }

    public void Dispose()
    {
        _encrypt.Dispose();
        _aes.Dispose();
        CryptographicOperations.ZeroMemory(_counter);
        CryptographicOperations.ZeroMemory(_keystream);
    }
}

internal static class AvcSamples
{
    public static void SelfTest()
    {
        var key=Enumerable.Range(0,16).Select(x=>(byte)x).ToArray();
        var input=Enumerable.Range(0,48).Select(x=>(byte)x).ToArray();
        using(var cipher=new StreamCipher(key,123))
        {
            cipher.Transform(input.AsSpan(0,11));cipher.Transform(input.AsSpan(11,17));cipher.Transform(input.AsSpan(28));
        }
        if(!Convert.ToHexString(input).Equals("b0b83c7d89518aa88bfc1389b3fc7a5863d31b8343fbf978d4017a970177bb1eb21f038262d0f131b1ee8dbfe72b8203",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Independent AES-CTR known-answer test failed");
        var configuration=Convert.FromHexString("0142001FFF E1 0009 6742001FF40501EC80 01 0002 68C0".Replace(" ",""));
        var parsed=Configuration(configuration);
        if(parsed.Width!=640 || parsed.Height!=480)throw new InvalidDataException("SPS dimensions mismatch");
        var sample=AnnexB(Convert.FromHexString("00000003658884"));
        if(!sample.Key || !sample.Sample.AsSpan().SequenceEqual(Convert.FromHexString("00000001658884")))
            throw new InvalidDataException("AVCC framing mismatch");
        try{AnnexB(Convert.FromHexString("000000050101"));throw new Exception("Malformed NAL accepted");}
        catch(InvalidDataException){}
        Console.WriteLine("PASS: independent split AES-CTR vector, synthetic H.264 dimensions, NAL framing, invalid length");
    }

    public static (byte[] Config,int Width,int Height) Configuration(ReadOnlySpan<byte> avcc)
    {
        if(avcc.Length<7 || avcc[0]!=1 || (avcc[4]&3)!=3)throw new InvalidDataException("Unsupported AVC configuration");
        int i=6;
        int spsCount=avcc[5]&31;
        if(spsCount is <1 or >16)throw new InvalidDataException("Invalid SPS count");
        using var output=new MemoryStream();
        byte[]? sps=null;
        for(int n=0;n<spsCount;n++)
        {
            byte[] nal=ReadNal(avcc,ref i,2);
            sps??=nal;
            output.Write(new byte[]{0,0,0,1});output.Write(nal);
        }
        if(i>=avcc.Length)throw new InvalidDataException("PPS count absent");
        int ppsCount=avcc[i++];
        if(ppsCount is <1 or >16)throw new InvalidDataException("Invalid PPS count");
        for(int n=0;n<ppsCount;n++)
        {
            byte[] nal=ReadNal(avcc,ref i,2);
            output.Write(new byte[]{0,0,0,1});output.Write(nal);
        }
        var (width,height)=SpsSize(sps!);
        return (output.ToArray(),width,height);
    }

    private static byte[] ReadNal(ReadOnlySpan<byte> bytes,ref int cursor,int lengthBytes)
    {
        if(cursor>bytes.Length-lengthBytes)throw new InvalidDataException("Truncated NAL length");
        uint size=lengthBytes==2?BinaryPrimitives.ReadUInt16BigEndian(bytes[cursor..]):BinaryPrimitives.ReadUInt32BigEndian(bytes[cursor..]);
        cursor+=lengthBytes;
        if(size==0 || size>bytes.Length-cursor)throw new InvalidDataException("Invalid NAL size");
        byte[] nal=bytes.Slice(cursor,checked((int)size)).ToArray();cursor+=nal.Length;return nal;
    }

    public static (byte[] Sample,bool Key) AnnexB(ReadOnlySpan<byte> avcc)
    {
        int cursor=0;
        bool key=false;
        using var output=new MemoryStream();
        while(cursor<avcc.Length)
        {
            byte[] nal=ReadNal(avcc,ref cursor,4);
            key|=(nal[0]&31)==5;
            output.Write(new byte[]{0,0,0,1});output.Write(nal);
        }
        return (output.ToArray(),key);
    }

    private sealed class Bits
    {
        private readonly byte[] _bytes;
        private int _bit;
        public Bits(byte[] bytes)=>_bytes=bytes;
        public int Read(int count)
        {
            if(count<0 || count>24 || _bit+count>_bytes.Length*8)throw new InvalidDataException("Truncated SPS");
            int value=0;
            for(int i=0;i<count;i++) {value=(value<<1)|((_bytes[_bit>>3]>>(7-(_bit&7)))&1);_bit++;}
            return value;
        }
        public int Ue()
        {
            int zeros=0;
            while(Read(1)==0)if(++zeros>20)throw new InvalidDataException("SPS field too large");
            return ((1<<zeros)-1)+Read(zeros);
        }
        public int Se() {int v=Ue();return (v&1)==0?-(v/2):(v+1)/2;}
    }

    private static (int Width,int Height) SpsSize(byte[] nal)
    {
        if(nal.Length<4 || (nal[0]&31)!=7)throw new InvalidDataException("Missing SPS");
        var rbsp=new List<byte>();
        int zero=0;
        foreach(byte value in nal.Skip(1))
        {
            if(zero>=2 && value==3){zero=0;continue;}
            rbsp.Add(value);zero=value==0?zero+1:0;
        }
        var bits=new Bits(rbsp.ToArray());
        int profile=bits.Read(8);bits.Read(8);bits.Read(8);bits.Ue();
        int chroma=1,separate=0;
        if(profile is 100 or 110 or 122 or 244 or 44 or 83 or 86 or 118 or 128 or 138 or 139 or 134 or 135)
        {
            chroma=bits.Ue();
            if(chroma>3)throw new InvalidDataException("Unsupported chroma format");
            if(chroma==3)separate=bits.Read(1);
            bits.Ue();bits.Ue();bits.Read(1);
            if(bits.Read(1)==1)
            {
                for(int i=0;i<(chroma!=3?8:12);i++)
                    if(bits.Read(1)==1)
                    {
                        int last=8,next=8,size=i<6?16:64;
                        for(int j=0;j<size;j++)
                        {
                            if(next!=0)next=(last+bits.Se()+256)%256;
                            last=next==0?last:next;
                        }
                    }
            }
        }
        bits.Ue();
        int poc=bits.Ue();
        if(poc==0)bits.Ue();
        else if(poc==1)
        {
            bits.Read(1);bits.Se();bits.Se();int n=bits.Ue();
            if(n>255)throw new InvalidDataException("SPS POC too large");
            for(int i=0;i<n;i++)bits.Se();
        }
        else if(poc!=2)throw new InvalidDataException("Unsupported POC");
        bits.Ue();bits.Read(1);
        int width=checked((bits.Ue()+1)*16),map=bits.Ue()+1,frameOnly=bits.Read(1);
        int height=checked(map*16*(2-frameOnly));
        if(frameOnly==0)bits.Read(1);
        bits.Read(1);
        if(bits.Read(1)==1)
        {
            int chromaArray=separate==1?0:chroma;
            int cropX=chromaArray is 1 or 2?2:1,cropY=(chromaArray==1?2:1)*(2-frameOnly);
            width-=cropX*(bits.Ue()+bits.Ue());height-=cropY*(bits.Ue()+bits.Ue());
        }
        if(width is <16 or >8192 || height is <16 or >8192)throw new InvalidDataException("Invalid SPS dimensions");
        return(width,height);
    }
}