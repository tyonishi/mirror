using System.Buffers.Binary;
using System.Security.Cryptography;
using Mirror.Audio;

internal static class AudioSelfTest
{
    internal static void Run(string fixture)
    {
        // RTP and CBC test uses synthetic bytes only.
        byte[] key=Enumerable.Range(0,16).Select(i=>(byte)i).ToArray();
        byte[] iv=Enumerable.Range(16,16).Select(i=>(byte)i).ToArray();
        byte[] plain=Enumerable.Range(0,35).Select(i=>(byte)(i*3)).ToArray();
        byte[] packet=new byte[12+plain.Length];
        packet[0]=0x80; packet[1]=0x60;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2,2),65535);
        using(var aes=Aes.Create())
        {
            aes.Key=key;
            aes.EncryptCbc(plain.AsSpan(0,32),iv,packet.AsSpan(12,32),PaddingMode.None);
        }
        plain.AsSpan(32).CopyTo(packet.AsSpan(44));
        if(!AudioRtpReceiver.TryReadRtp(packet,out ushort seq,out int offset,out int length) ||
           seq!=65535 || offset!=12 || length!=35 ||
           !AudioRtpReceiver.Decrypt(packet.AsSpan(offset,length),key,iv).SequenceEqual(plain))
            throw new InvalidDataException("RTP/CBC fixture mismatch.");
        if(AudioRtpReceiver.TryReadRtp(packet.AsSpan(0,12),out _,out _,out _))
            throw new InvalidDataException("Short RTP accepted.");
        Console.WriteLine("PASS: synthetic RTP and AES-CBC full blocks plus plaintext tail");

        using var eld=new AudioDecoder(8);
        short[] silent=new short[4096];
        for(int i=0;i<12;i++)
        {
            int samples=eld.Decode(new byte[32],silent);
            if(samples!=480 || silent.Take(samples*2).Any(value=>value!=0))
                throw new InvalidDataException("AAC-ELD synthetic silence regression: "+samples);
        }
        Console.WriteLine("PASS: AAC-ELD 12/12 synthetic silent access units, 480 stereo samples each");
        using var decoder=new AudioDecoder(4);
        byte[] data=File.ReadAllBytes(fixture);
        short[] pcm=new short[4096];
        int decoded=0, nonzero=0;
        for(int i=0; i+7<=data.Length;)
        {
            if(data[i]!=255 || (data[i+1]&0xf0)!=0xf0)throw new InvalidDataException("Bad ADTS.");
            int header=(data[i+1]&1)!=0?7:9;
            int lengthAdts=((data[i+3]&3)<<11)|(data[i+4]<<3)|(data[i+5]>>5);
            if(lengthAdts<=header || i+lengthAdts>data.Length)throw new InvalidDataException("Bad ADTS length.");
            int samples=decoder.Decode(data.AsSpan(i+header,lengthAdts-header).ToArray(),pcm);
            if(samples<0)throw new InvalidDataException("AAC decode error "+samples);
            if(samples>0)
            {
                decoded+=samples;
                nonzero+=pcm.Take(samples*2).Count(x=>x!=0);
            }
            i+=lengthAdts;
        }
        if(decoded<4096 || nonzero==0)throw new InvalidDataException("Synthetic signal did not decode.");
        Console.WriteLine($"PASS: AAC-LC synthetic nonmusical test signal, {decoded} stereo samples, {nonzero} nonzero values.");
    }
}